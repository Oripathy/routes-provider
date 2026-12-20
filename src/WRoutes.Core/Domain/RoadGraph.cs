using WRoutes.Core.Domain;
using WRoutes.Core.Units;

namespace WRoutes.Core.Domain;

/// <summary>
/// Неизменяемый граф дорог. Хранение — массивы и CSR-смежность, без объектов на ребро.
/// Граф строится <see cref="RoadGraphBuilder"/> и после сборки не меняется.
/// </summary>
public sealed class RoadGraph
{
    private readonly Node[] _nodes;
    private readonly Edge[] _edges;
    private readonly GeoPoint[] _geometry;
    private readonly int[] _firstOutgoing;
    private readonly int[] _outgoing;

    internal RoadGraph(Node[] nodes, Edge[] edges, GeoPoint[] geometry, int[] firstOutgoing, int[] outgoing)
    {
        _nodes = nodes;
        _edges = edges;
        _geometry = geometry;
        _firstOutgoing = firstOutgoing;
        _outgoing = outgoing;
    }

    public int NodeCount => _nodes.Length;

    public int EdgeCount => _edges.Length;

    public Node Node(NodeId id) => _nodes[id.Value];

    public Edge Edge(EdgeId id) => _edges[id.Value];

    public GeoPoint Position(NodeId id) => _nodes[id.Value].Position;

    /// <summary>Индексы рёбер, выходящих из узла.</summary>
    public ReadOnlySpan<int> OutgoingEdges(NodeId id)
    {
        var start = _firstOutgoing[id.Value];
        var count = _firstOutgoing[id.Value + 1] - start;
        return _outgoing.AsSpan(start, count);
    }

    /// <summary>Геометрия участка: от узла <c>From</c> к узлу <c>To</c>.</summary>
    public ReadOnlySpan<GeoPoint> Geometry(Edge edge) =>
        _geometry.AsSpan(edge.FirstGeometryPoint, edge.GeometryPointCount);

    /// <summary>
    /// Обратное ребро той же двусторонней дороги: из <c>To</c> в <c>From</c> с обратной
    /// геометрией. Для односторонних рёбер возвращает null.
    /// </summary>
    public EdgeId? ReverseEdge(EdgeId id)
    {
        var edge = Edge(id);
        var geometry = Geometry(edge);
        if (geometry.Length == 0)
        {
            return null;
        }

        foreach (var candidate in OutgoingEdges(edge.To))
        {
            var other = Edge(new EdgeId(candidate));
            if (other.From != edge.To || other.To != edge.From
                || other.GeometryPointCount != edge.GeometryPointCount
                || other.Class != edge.Class)
            {
                continue;
            }

            var otherGeometry = Geometry(other);
            if (otherGeometry.Length > 0
                && otherGeometry[0] == geometry[^1]
                && otherGeometry[^1] == geometry[0])
            {
                return new EdgeId(candidate);
            }
        }

        return null;
    }
}

/// <summary>Сборщик графа: единственное место, где граф создаётся.</summary>
public sealed class RoadGraphBuilder
{
    private readonly List<Node> _nodes = new();
    private readonly List<Edge> _edges = new();
    private readonly List<GeoPoint> _geometry = new();

    public NodeId AddNode(GeoPoint position, byte signals = 0)
    {
        _nodes.Add(new Node(position, signals));
        return new NodeId(_nodes.Count - 1);
    }

    /// <summary>Добавляет направленное ребро; геометрия копируется в общий массив.</summary>
    public EdgeId AddEdge(
        NodeId from,
        NodeId to,
        Meters length,
        Kph speedLimit,
        byte lanes,
        byte signals,
        VehiclesPerHour capacity,
        Meters? maxHeight,
        double? maxWeight,
        RoadClass roadClass,
        EdgeFlags flags,
        ReadOnlySpan<GeoPoint> geometry)
    {
        if (from.Value < 0 || from.Value >= _nodes.Count)
        {
            throw new CoreException(ErrorCode.OutOfRange, "ребро ссылается на несуществующий узел From");
        }

        if (to.Value < 0 || to.Value >= _nodes.Count)
        {
            throw new CoreException(ErrorCode.OutOfRange, "ребро ссылается на несуществующий узел To");
        }

        if (lanes == 0)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "у ребра должно быть хотя бы одна полоса");
        }

        var offset = _geometry.Count;
        foreach (var point in geometry)
        {
            _geometry.Add(point);
        }

        _edges.Add(new Edge(
            from,
            to,
            length,
            speedLimit,
            lanes,
            signals,
            capacity,
            maxHeight,
            maxWeight,
            roadClass,
            flags,
            offset,
            geometry.Length));

        return new EdgeId(_edges.Count - 1);
    }

    /// <summary>Собирает CSR-смежность и фиксирует граф.</summary>
    public RoadGraph Build()
    {
        var firstOutgoing = new int[_nodes.Count + 1];
        foreach (var edge in _edges)
        {
            firstOutgoing[edge.From.Value + 1]++;
        }

        for (var i = 1; i < firstOutgoing.Length; i++)
        {
            firstOutgoing[i] += firstOutgoing[i - 1];
        }

        var cursor = (int[])firstOutgoing.Clone();
        var outgoing = new int[_edges.Count];
        for (var i = 0; i < _edges.Count; i++)
        {
            var from = _edges[i].From.Value;
            outgoing[cursor[from]++] = i;
        }

        return new RoadGraph(_nodes.ToArray(), _edges.ToArray(), _geometry.ToArray(), firstOutgoing, outgoing);
    }
}
