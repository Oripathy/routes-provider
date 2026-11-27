using System.IO.Compression;
using System.Text;
using WRoutes.Core;
using WRoutes.Core.Domain;
using WRoutes.Core.Units;

namespace WRoutes.Data.Storage;

/// <summary>
/// Сохранение и загрузка графа. Формат потоковый: заголовок, затем Brotli и двоичные
/// массивы. Никаких промежуточных строк и DTO — граф на миллионы рёбер не должен
/// требовать лишней памяти.
/// </summary>
public static class GraphStore
{
    /// <summary>Текущая версия формата. Меняется при изменении структуры файла.</summary>
    public const int CurrentVersion = 3;

    private static readonly byte[] Magic = "WRG1"u8.ToArray();

    public static void Save(RoadGraph graph, string path)
    {
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
        file.Write(Magic);
        file.Write(BitConverter.GetBytes(CurrentVersion));

        using var compressor = new BrotliStream(file, CompressionLevel.Fastest, leaveOpen: true);
        using var writer = new BinaryWriter(compressor, Encoding.UTF8, leaveOpen: true);

        writer.Write(graph.NodeCount);
        writer.Write(graph.EdgeCount);

        for (var i = 0; i < graph.NodeCount; i++)
        {
            var node = graph.Node(new NodeId(i));
            writer.Write(node.Position.Lat);
            writer.Write(node.Position.Lon);
            writer.Write(node.Signals);
        }

        var geometryCount = 0;
        for (var i = 0; i < graph.EdgeCount; i++)
        {
            var edge = graph.Edge(new EdgeId(i));
            writer.Write(edge.From.Value);
            writer.Write(edge.To.Value);
            writer.Write(edge.Length.Value);
            writer.Write(edge.SpeedLimit.Value);
            writer.Write(edge.Lanes);
            writer.Write(edge.Signals);
            writer.Write(edge.Capacity.Value);

            writer.Write(edge.MaxHeight is not null);
            writer.Write(edge.MaxHeight?.Value ?? 0);

            writer.Write(edge.MaxWeight is not null);
            writer.Write(edge.MaxWeight ?? 0);

            writer.Write((byte)edge.Class);
            writer.Write((int)edge.Flags);
            writer.Write(edge.FirstGeometryPoint);
            writer.Write(edge.GeometryPointCount);

            geometryCount += edge.GeometryPointCount;
        }

        writer.Write(geometryCount);
        for (var i = 0; i < graph.EdgeCount; i++)
        {
            foreach (var point in graph.Geometry(graph.Edge(new EdgeId(i))))
            {
                writer.Write(point.Lat);
                writer.Write(point.Lon);
            }
        }
    }

    public static RoadGraph Load(string path)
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

        using var decompressor = new BrotliStream(file, CompressionMode.Decompress, leaveOpen: true);
        using var reader = new BinaryReader(decompressor, Encoding.UTF8, leaveOpen: true);

        var nodeCount = reader.ReadInt32();
        var edgeCount = reader.ReadInt32();

        if (nodeCount < 0 || edgeCount < 0)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "файл графа: отрицательное число узлов или рёбер");
        }

        var builder = new RoadGraphBuilder();
        for (var i = 0; i < nodeCount; i++)
        {
            var lat = reader.ReadDouble();
            var lon = reader.ReadDouble();
            var signals = reader.ReadByte();
            builder.AddNode(GeoPoint.Create(lat, lon), signals);
        }

        var edges = new EdgeRecord[edgeCount];
        var geometryCount = 0;

        for (var i = 0; i < edgeCount; i++)
        {
            var record = new EdgeRecord
            {
                From = reader.ReadInt32(),
                To = reader.ReadInt32(),
                Length = reader.ReadDouble(),
                Speed = reader.ReadDouble(),
                Lanes = reader.ReadByte(),
                Signals = reader.ReadByte(),
                Capacity = reader.ReadInt32(),
                HasMaxHeight = reader.ReadBoolean(),
                MaxHeight = reader.ReadDouble(),
                HasMaxWeight = reader.ReadBoolean(),
                MaxWeight = reader.ReadDouble(),
                Class = (RoadClass)reader.ReadByte(),
                Flags = (EdgeFlags)reader.ReadInt32(),
                GeometryOffset = geometryCount,
                GeometryCount = 0,
            };

            var offset = reader.ReadInt32();
            var count = reader.ReadInt32();
            record.GeometryOffset = offset;
            record.GeometryCount = count;
            edges[i] = record;
            geometryCount += count;
        }

        var totalGeometry = reader.ReadInt32();
        if (totalGeometry != geometryCount)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "файл графа: несовпадение объёма геометрии");
        }

        var points = new GeoPoint[totalGeometry];
        for (var i = 0; i < totalGeometry; i++)
        {
            var lat = reader.ReadDouble();
            var lon = reader.ReadDouble();
            points[i] = GeoPoint.Create(lat, lon);
        }

        foreach (var record in edges)
        {
            if (record.GeometryOffset < 0 || record.GeometryCount < 0
                || record.GeometryOffset + record.GeometryCount > points.Length)
            {
                throw new CoreException(ErrorCode.InvalidScenario, "файл графа: геометрия ребра выходит за границы массива");
            }

            builder.AddEdge(
                new NodeId(record.From),
                new NodeId(record.To),
                Meters.Create(record.Length),
                Kph.Create(record.Speed),
                record.Lanes,
                record.Signals,
                VehiclesPerHour.Create(record.Capacity),
                record.HasMaxHeight ? Meters.Create(record.MaxHeight) : null,
                record.HasMaxWeight ? record.MaxWeight : null,
                record.Class,
                record.Flags,
                points.AsSpan(record.GeometryOffset, record.GeometryCount));
        }

        return builder.Build();
    }

    private struct EdgeRecord
    {
        public int From;

        public int To;

        public double Length;

        public double Speed;

        public byte Lanes;

        public byte Signals;

        public int Capacity;

        public bool HasMaxHeight;

        public double MaxHeight;

        public bool HasMaxWeight;

        public double MaxWeight;

        public RoadClass Class;

        public EdgeFlags Flags;

        public int GeometryOffset;

        public int GeometryCount;
    }
}
