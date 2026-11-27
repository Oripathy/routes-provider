using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using WRoutes.Core;
using WRoutes.Core.Domain;
using WRoutes.Core.Units;

namespace WRoutes.Data.Storage;

/// <summary>Сохранение и загрузка графа: заголовок с версией, затем Brotli + JSON.</summary>
public static class GraphStore
{
    /// <summary>Текущая версия формата. Меняется при изменении DTO.</summary>
    public const int CurrentVersion = 2;

    private static readonly byte[] Magic = "WRG1"u8.ToArray();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public static void Save(RoadGraph graph, string path)
    {
        var dto = ToDto(graph);
        var json = JsonSerializer.SerializeToUtf8Bytes(dto, JsonOptions);

        using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
        output.Write(Magic);
        output.Write(BitConverter.GetBytes(CurrentVersion));

        using var compressor = new BrotliStream(output, CompressionLevel.Optimal, leaveOpen: true);
        compressor.Write(json);
    }

    public static RoadGraph Load(string path)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);

        var magic = new byte[Magic.Length];
        input.ReadExactly(magic);
        if (!magic.AsSpan().SequenceEqual(Magic))
        {
            throw new CoreException(ErrorCode.InvalidScenario, $"файл графа «{path}»: неверная подпись, это не файл графа");
        }

        var versionBytes = new byte[4];
        input.ReadExactly(versionBytes);
        var version = BitConverter.ToInt32(versionBytes);
        if (version != CurrentVersion)
        {
            throw new CoreException(
                ErrorCode.InvalidScenario,
                $"файл графа версии {version}, программа ожидает {CurrentVersion}: пересоберите граф из PBF");
        }

        using var decompressor = new BrotliStream(input, CompressionMode.Decompress, leaveOpen: true);
        var dto = JsonSerializer.Deserialize<GraphDto>(decompressor, JsonOptions)
                  ?? throw new CoreException(ErrorCode.InvalidScenario, "файл графа пуст");

        return FromDto(dto);
    }

    private static GraphDto ToDto(RoadGraph graph)
    {
        var nodes = new NodeDto[graph.NodeCount];
        for (var i = 0; i < graph.NodeCount; i++)
        {
            var node = graph.Node(new NodeId(i));
            nodes[i] = new NodeDto { Lat = node.Position.Lat, Lon = node.Position.Lon, Signals = node.Signals };
        }

        var edges = new EdgeDto[graph.EdgeCount];
        var geometry = new List<GeoDto>();
        for (var i = 0; i < graph.EdgeCount; i++)
        {
            var edge = graph.Edge(new EdgeId(i));
            var offset = geometry.Count;
            foreach (var point in graph.Geometry(edge))
            {
                geometry.Add(new GeoDto { Lat = point.Lat, Lon = point.Lon });
            }

            edges[i] = new EdgeDto
            {
                From = edge.From.Value,
                To = edge.To.Value,
                Length = edge.Length.Value,
                Speed = edge.SpeedLimit.Value,
                Lanes = edge.Lanes,
                Signals = edge.Signals,
                Capacity = edge.Capacity.Value,
                MaxHeight = edge.MaxHeight?.Value,
                MaxWeight = edge.MaxWeight,
                Class = edge.Class,
                Flags = edge.Flags,
                GeometryOffset = offset,
                GeometryCount = edge.GeometryPointCount,
            };
        }

        return new GraphDto { Version = CurrentVersion, Nodes = nodes, Edges = edges, Geometry = geometry.ToArray() };
    }

    private static RoadGraph FromDto(GraphDto dto)
    {
        var builder = new RoadGraphBuilder();
        foreach (var node in dto.Nodes)
        {
            builder.AddNode(GeoPoint.Create(node.Lat, node.Lon), node.Signals);
        }

        foreach (var edge in dto.Edges)
        {
            if (edge.GeometryOffset < 0 || edge.GeometryCount < 0 || edge.GeometryOffset + edge.GeometryCount > dto.Geometry.Length)
            {
                throw new CoreException(ErrorCode.InvalidScenario, "файл графа: геометрия ребра выходит за границы массива");
            }

            var points = new GeoPoint[edge.GeometryCount];
            for (var i = 0; i < points.Length; i++)
            {
                var point = dto.Geometry[edge.GeometryOffset + i];
                points[i] = GeoPoint.Create(point.Lat, point.Lon);
            }

            builder.AddEdge(
                new NodeId(edge.From),
                new NodeId(edge.To),
                Meters.Create(edge.Length),
                Kph.Create(edge.Speed),
                edge.Lanes,
                edge.Signals,
                VehiclesPerHour.Create(edge.Capacity),
                edge.MaxHeight is null ? null : Meters.Create(edge.MaxHeight.Value),
                edge.MaxWeight,
                edge.Class,
                edge.Flags,
                points);
        }

        return builder.Build();
    }

    private sealed class GraphDto
    {
        public int Version { get; set; }

        public NodeDto[] Nodes { get; set; } = Array.Empty<NodeDto>();

        public EdgeDto[] Edges { get; set; } = Array.Empty<EdgeDto>();

        public GeoDto[] Geometry { get; set; } = Array.Empty<GeoDto>();
    }

    private sealed class NodeDto
    {
        public double Lat { get; set; }

        public double Lon { get; set; }

        public byte Signals { get; set; }
    }

    private sealed class GeoDto
    {
        public double Lat { get; set; }

        public double Lon { get; set; }
    }

    private sealed class EdgeDto
    {
        public int From { get; set; }

        public int To { get; set; }

        public double Length { get; set; }

        public double Speed { get; set; }

        public byte Lanes { get; set; }

        public byte Signals { get; set; }

        public int Capacity { get; set; }

        public double? MaxHeight { get; set; }

        public double? MaxWeight { get; set; }

        public RoadClass Class { get; set; }

        public EdgeFlags Flags { get; set; }

        public int GeometryOffset { get; set; }

        public int GeometryCount { get; set; }
    }
}

