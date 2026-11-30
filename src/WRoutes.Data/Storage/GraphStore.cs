using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using WRoutes.Core;
using WRoutes.Core.Domain;
using WRoutes.Core.Units;

namespace WRoutes.Data.Storage;

/// <summary>
/// Сохранение и загрузка графа. Формат версии 5 — колоночный: одинаковые поля лежат рядом,
/// поэтому Brotli сжимает их в разы лучше, чем перемешанные записи. Координаты квантуются
/// до 1e-7 градуса, геометрия ребра пишется первой точкой и дельтами в zigzag-varint.
/// </summary>
public static class GraphStore
{
    /// <summary>Текущая версия формата. Меняется при изменении структуры файла.</summary>
    public const int CurrentVersion = 5;

    /// <summary>Доля градуса на единицу координаты: 1e-6 ≈ 11 см.</summary>
    private const double CoordinateScale = 1e6;

    private static readonly byte[] Magic = "WRG1"u8.ToArray();

    public static void Save(RoadGraph graph, string path)
    {
        var payload = BuildPayload(graph);

        using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
        file.Write(Magic);
        file.Write(BitConverter.GetBytes(CurrentVersion));

        using var compressor = new BrotliStream(file, CompressionLevelFor(Environment.GetEnvironmentVariable("WR_GRAPH_COMPRESSION")), leaveOpen: true);
        compressor.Write(payload);
    }

    private static byte[] BuildPayload(RoadGraph graph)
    {
        var nodeCount = graph.NodeCount;
        var edgeCount = graph.EdgeCount;
        var geometryCount = 0;
        for (var i = 0; i < edgeCount; i++)
        {
            geometryCount += graph.Edge(new EdgeId(i)).GeometryPointCount;
        }

        using var output = new MemoryStream(1 << 20);
        using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);

        writer.Write(nodeCount);
        writer.Write(edgeCount);
        writer.Write(geometryCount);

        var lat = new int[nodeCount];
        var lon = new int[nodeCount];
        var signals = new byte[nodeCount];
        for (var i = 0; i < nodeCount; i++)
        {
            var node = graph.Node(new NodeId(i));
            lat[i] = Quantize(node.Position.Lat);
            lon[i] = Quantize(node.Position.Lon);
            signals[i] = node.Signals;
        }

        WriteIntColumn(writer, lat);
        WriteIntColumn(writer, lon);
        writer.Write(signals);

        var from = new int[edgeCount];
        var to = new int[edgeCount];
        var length = new float[edgeCount];
        var speed = new byte[edgeCount];
        var lanes = new byte[edgeCount];
        var edgeSignals = new byte[edgeCount];
        var classes = new byte[edgeCount];
        var flags = new byte[edgeCount];
        var capacity = new ushort[edgeCount];
        var height = new ushort[edgeCount];
        var weight = new ushort[edgeCount];
        var points = new ushort[edgeCount];

        for (var i = 0; i < edgeCount; i++)
        {
            var edge = graph.Edge(new EdgeId(i));
            from[i] = edge.From.Value;
            to[i] = edge.To.Value;
            length[i] = (float)edge.Length.Value;
            speed[i] = (byte)Math.Clamp(Math.Round(edge.SpeedLimit.Value), 1, 255);
            lanes[i] = edge.Lanes;
            edgeSignals[i] = edge.Signals;
            classes[i] = (byte)edge.Class;
            flags[i] = (byte)edge.Flags;
            capacity[i] = (ushort)Math.Clamp(edge.Capacity.Value, 0, ushort.MaxValue);
            height[i] = edge.MaxHeight is null ? (ushort)0 : (ushort)Math.Clamp(Math.Round(edge.MaxHeight.Value.Value * 10), 1, ushort.MaxValue);
            weight[i] = edge.MaxWeight is null ? (ushort)0 : (ushort)Math.Clamp(Math.Round(edge.MaxWeight.Value * 10), 1, ushort.MaxValue);
            points[i] = (ushort)edge.GeometryPointCount;
            if (edge.GeometryPointCount > ushort.MaxValue)
            {
                throw new CoreException(
                    ErrorCode.InvalidScenario,
                    $"ребро {i}: {edge.GeometryPointCount} точек геометрии не помещаются в формат");
            }
        }

        WriteIntColumn(writer, from);
        WriteIntColumn(writer, to);
        WriteFloatColumn(writer, length);
        writer.Write(speed);
        writer.Write(lanes);
        writer.Write(edgeSignals);
        writer.Write(classes);
        writer.Write(flags);
        WriteUShortColumn(writer, capacity);
        WriteUShortColumn(writer, height);
        WriteUShortColumn(writer, weight);
        WriteUShortColumn(writer, points);

        // Геометрия: первая точка абсолютная, остальные — дельты в zigzag-varint.
        using var geometryStream = new MemoryStream(1 << 20);
        using var geometryWriter = new BinaryWriter(geometryStream, Encoding.UTF8, leaveOpen: true);

        for (var i = 0; i < edgeCount; i++)
        {
            var edge = graph.Edge(new EdgeId(i));
            var geometry = graph.Geometry(edge);
            if (geometry.Length == 0)
            {
                continue;
            }

            var previousLat = Quantize(geometry[0].Lat);
            var previousLon = Quantize(geometry[0].Lon);
            geometryWriter.Write(previousLat);
            geometryWriter.Write(previousLon);

            for (var k = 1; k < geometry.Length; k++)
            {
                var currentLat = Quantize(geometry[k].Lat);
                var currentLon = Quantize(geometry[k].Lon);
                WriteZigZag(geometryWriter, currentLat - previousLat);
                WriteZigZag(geometryWriter, currentLon - previousLon);
                previousLat = currentLat;
                previousLon = currentLon;
            }
        }

        geometryWriter.Flush();
        geometryStream.WriteTo(output);
        writer.Flush();

        return output.ToArray();
    }

    public static RoadGraph Load(string path) => Load(path, null);

    /// <summary>
    /// Загружает весь граф или только область: узлы внутри прямоугольника и рёбра,
    /// у которых оба конца попали внутрь. Остальные рёбра разбираются, но не материализуются,
    /// поэтому память зависит от площади области, а не от размера файла.
    /// </summary>
    public static RoadGraph Load(string path, GraphBounds? bounds)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);

        var magic = new byte[Magic.Length];
        file.ReadExactly(magic);
        if (!magic.AsSpan().SequenceEqual(Magic))
        {
            throw new CoreException(ErrorCode.InvalidScenario, $"файл графа «{path}»: неверная подпись, это не файл графа");
        }

        var versionBytes = new byte[4];
        file.ReadExactly(versionBytes);
        var version = BitConverter.ToInt32(versionBytes);
        if (version != CurrentVersion)
        {
            throw new CoreException(
                ErrorCode.InvalidScenario,
                $"файл графа версии {version}, программа ожидает {CurrentVersion}: пересоберите граф из PBF");
        }

        byte[] payload;
        using (var decompressor = new BrotliStream(file, CompressionMode.Decompress, leaveOpen: true))
        using (var buffer = new MemoryStream(1 << 20))
        {
            decompressor.CopyTo(buffer);
            payload = buffer.ToArray();
        }

        var span = payload.AsSpan();
        var offset = 0;
        var nodeCount = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(offset, 4));
        offset += 4;
        var edgeCount = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(offset, 4));
        offset += 4;
        var geometryCount = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(offset, 4));
        offset += 4;

        if (nodeCount < 0 || edgeCount < 0 || geometryCount < 0)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "файл графа: отрицательные размеры");
        }

        var nodesLat = ReadIntColumn(span, ref offset, nodeCount);
        var nodesLon = ReadIntColumn(span, ref offset, nodeCount);
        var signals = span.Slice(offset, nodeCount).ToArray();
        offset += nodeCount;

        var builder = new RoadGraphBuilder();
        var remap = new int[nodeCount];
        var keptNodes = 0;
        for (var i = 0; i < nodeCount; i++)
        {
            var lat = nodesLat[i] / CoordinateScale;
            var lon = nodesLon[i] / CoordinateScale;
            if (bounds is { } area && !area.Contains(lat, lon))
            {
                remap[i] = -1;
                continue;
            }

            remap[i] = keptNodes++;
            builder.AddNode(GeoPoint.Create(lat, lon), signals[i]);
        }

        var from = ReadIntColumn(span, ref offset, edgeCount);
        var to = ReadIntColumn(span, ref offset, edgeCount);
        var length = ReadFloatColumn(span, ref offset, edgeCount);
        var speed = Take(span, ref offset, edgeCount);
        var lanes = Take(span, ref offset, edgeCount);
        var edgeSignals = Take(span, ref offset, edgeCount);
        var classes = Take(span, ref offset, edgeCount);
        var flags = Take(span, ref offset, edgeCount);
        var capacity = ReadUShortColumn(span, ref offset, edgeCount);
        var height = ReadUShortColumn(span, ref offset, edgeCount);
        var weight = ReadUShortColumn(span, ref offset, edgeCount);
        var points = ReadUShortColumn(span, ref offset, edgeCount);

        var geometry = new List<GeoPoint>(16);
        var keptEdges = 0;

        for (var i = 0; i < edgeCount; i++)
        {
            var count = points[i];
            var currentLat = 0;
            var currentLon = 0;
            geometry.Clear();

            for (var k = 0; k < count; k++)
            {
                if (k == 0)
                {
                    currentLat = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(offset, 4));
                    offset += 4;
                    currentLon = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(offset, 4));
                    offset += 4;
                }
                else
                {
                    currentLat += ReadZigZag(span, ref offset);
                    currentLon += ReadZigZag(span, ref offset);
                }

                // Геометрию копим только для нужных рёбер: остальные достаточно пропустить.
                if (remap[from[i]] >= 0 && remap[to[i]] >= 0)
                {
                    geometry.Add(GeoPoint.Create(currentLat / CoordinateScale, currentLon / CoordinateScale));
                }
            }

            if (remap[from[i]] < 0 || remap[to[i]] < 0)
            {
                continue;
            }

            keptEdges++;
            builder.AddEdge(
                new NodeId(remap[from[i]]),
                new NodeId(remap[to[i]]),
                Meters.Create(length[i]),
                Kph.Create(speed[i]),
                lanes[i],
                edgeSignals[i],
                VehiclesPerHour.Create(capacity[i]),
                height[i] == 0 ? null : Meters.Create(height[i] / 10.0),
                weight[i] == 0 ? null : weight[i] / 10.0,
                (RoadClass)classes[i],
                (EdgeFlags)flags[i],
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(geometry));
        }

        if (offset != span.Length)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "файл графа: лишние данные после геометрии");
        }

        if (bounds is not null && keptEdges == 0)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "в выбранной области нет дорог");
        }

        return builder.Build();
    }

    private static void WriteIntColumn(BinaryWriter writer, int[] values) =>
        writer.Write(MemoryMarshal.AsBytes(values.AsSpan()));

    private static void WriteFloatColumn(BinaryWriter writer, float[] values) =>
        writer.Write(MemoryMarshal.AsBytes(values.AsSpan()));

    private static void WriteUShortColumn(BinaryWriter writer, ushort[] values) =>
        writer.Write(MemoryMarshal.AsBytes(values.AsSpan()));

    private static int[] ReadIntColumn(ReadOnlySpan<byte> span, ref int offset, int count)
    {
        var result = new int[count];
        var bytes = span.Slice(offset, count * 4);
        for (var i = 0; i < count; i++)
        {
            result[i] = BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(i * 4, 4));
        }

        offset += count * 4;
        return result;
    }

    private static float[] ReadFloatColumn(ReadOnlySpan<byte> span, ref int offset, int count)
    {
        var result = new float[count];
        var bytes = span.Slice(offset, count * 4);
        for (var i = 0; i < count; i++)
        {
            result[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.Slice(i * 4, 4));
        }

        offset += count * 4;
        return result;
    }

    private static ushort[] ReadUShortColumn(ReadOnlySpan<byte> span, ref int offset, int count)
    {
        var result = new ushort[count];
        var bytes = span.Slice(offset, count * 2);
        for (var i = 0; i < count; i++)
        {
            result[i] = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(i * 2, 2));
        }

        offset += count * 2;
        return result;
    }

    private static byte[] Take(ReadOnlySpan<byte> span, ref int offset, int count)
    {
        var result = span.Slice(offset, count).ToArray();
        offset += count;
        return result;
    }

    private static void WriteZigZag(BinaryWriter writer, int value)
    {
        var encoded = (uint)((value << 1) ^ (value >> 31));
        while (encoded >= 0x80)
        {
            writer.Write((byte)(encoded | 0x80));
            encoded >>= 7;
        }

        writer.Write((byte)encoded);
    }

    private static int ReadZigZag(ReadOnlySpan<byte> span, ref int offset)
    {
        uint result = 0;
        var shift = 0;
        while (true)
        {
            var b = span[offset++];
            result |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                break;
            }

            shift += 7;
            if (shift > 28)
            {
                throw new CoreException(ErrorCode.InvalidScenario, "файл графа: слишком длинный varint в геометрии");
            }
        }

        return (int)(result >> 1) ^ -(int)(result & 1);
    }

    private static int Quantize(double degrees) => (int)Math.Round(degrees * CoordinateScale);

    private static CompressionLevel CompressionLevelFor(string? mode) => mode switch
    {
        "none" => CompressionLevel.NoCompression,
        "fastest" => CompressionLevel.Fastest,
        "smallest" => CompressionLevel.SmallestSize,
        _ => CompressionLevel.Optimal,
    };
}
