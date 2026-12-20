using WRoutes.Core.Domain;
using WRoutes.Core.Geo;
using WRoutes.Core.Scenarios;
using WRoutes.Core.Units;

namespace WRoutes.Core.Routing;

/// <summary>
/// Поиск маршрута по состояниям «ребро», а не «узел»: только так штраф за поворот
/// учитывается корректно. Дейкстра, A* и k-кратчайшие (Yen) используют один поиск.
/// </summary>
public static class PathFinder
{
    private const double Epsilon = 1e-9;

    /// <summary>Лучший маршрут по времени (Дейкстра).</summary>
    public static Route? Shortest(RoadGraph graph, Scenario scenario, CostModel cost, NodeId from, NodeId to)
    {
        var context = Context.Build(graph, scenario, cost);
        return Search(context, from, to, banned: null, startEdge: null, startCost: 0, heuristic: false);
    }

    /// <summary>Лучший маршрут по времени с эвристикой A*.</summary>
    public static Route? ShortestAStar(RoadGraph graph, Scenario scenario, CostModel cost, NodeId from, NodeId to)
    {
        var context = Context.Build(graph, scenario, cost);
        return Search(context, from, to, banned: null, startEdge: null, startCost: 0, heuristic: true);
    }

    /// <summary>k-кратчайшие маршруты без дублей (Yen).</summary>
    public static IReadOnlyList<Route> Alternatives(
        RoadGraph graph,
        Scenario scenario,
        CostModel cost,
        NodeId from,
        NodeId to,
        int count)
    {
        if (count <= 0)
        {
            return Array.Empty<Route>();
        }

        var context = Context.Build(graph, scenario, cost);
        var first = Search(context, from, to, banned: null, startEdge: null, startCost: 0, heuristic: false);
        if (first is null)
        {
            return Array.Empty<Route>();
        }

        var results = new List<Route> { first };
        var candidates = new List<Route>();

        while (results.Count < count)
        {
            var previous = results[^1];
            var found = false;

            for (var split = 0; split < previous.Edges.Count; split++)
            {
                var banned = new HashSet<EdgeId>();
                foreach (var route in results)
                {
                    if (route.Edges.Count > split && SharesPrefix(route.Edges, previous.Edges, split))
                    {
                        banned.Add(route.Edges[split]);
                    }
                }

                EdgeId? startEdge = split > 0 ? previous.Edges[split - 1] : null;
                var spurFrom = startEdge is { } state ? graph.Edge(state).To : from;
                var prefixCount = Math.Max(0, split - 1);
                var prefixDistance = PrefixDistance(graph, previous.Edges, prefixCount);

                // Стоимость пройденной части: рёбра 0..split-2 с поворотами между ними,
                // затем ребро split-1 и поворот с предыдущего ребра на него.
                var startCost = PrefixCost(context, previous.Edges, prefixCount);
                if (startEdge is { } edgeId)
                {
                    var edge = graph.Edge(edgeId);
                    startCost += context.Cost.EdgeTime(edge, scenario.Load).Value;
                    if (split > 1)
                    {
                        startCost += context.Cost
                            .TurnTime(
                                context.Approach(previous.Edges[split - 2].Value),
                                context.Departure(edgeId.Value))
                            .Value;
                    }
                }

                var spur = Search(
                    context,
                    spurFrom,
                    to,
                    banned,
                    startEdge,
                    startCost,
                    heuristic: false);

                if (spur is null)
                {
                    continue;
                }

                var combined = new List<EdgeId>(previous.Edges.Count + spur.Edges.Count);
                for (var i = 0; i < prefixCount; i++)
                {
                    combined.Add(previous.Edges[i]);
                }

                combined.AddRange(spur.Edges);

                if (TryAddCandidate(results, candidates, combined, spur.Time.Value, spur.Distance.Value + prefixDistance))
                {
                    found = true;
                }
            }

            if (!found || candidates.Count == 0)
            {
                break;
            }

            var bestIndex = 0;
            for (var i = 1; i < candidates.Count; i++)
            {
                if (candidates[i].Time.Value < candidates[bestIndex].Time.Value)
                {
                    bestIndex = i;
                }
            }

            results.Add(candidates[bestIndex]);
            candidates.RemoveAt(bestIndex);
        }

        return results;
    }

    /// <summary>
    /// Быстрые альтернативы для больших графов: после каждого найденного маршрута его
    /// рёбра штрафуются, и Дейкстра ищет следующий. Нужно K поисков вместо O(K·N) у Yen.
    /// Время маршрутов пересчитывается по реальным весам, без штрафа.
    /// </summary>
    public static IReadOnlyList<Route> AlternativesByPenalty(
        RoadGraph graph,
        Scenario scenario,
        CostModel cost,
        NodeId from,
        NodeId to,
        int count,
        double penaltyFactor = 3.0)
    {
        if (count <= 0 || penaltyFactor <= 1.0)
        {
            return Array.Empty<Route>();
        }

        var context = Context.Build(graph, scenario, cost);
        var results = new List<Route>();
        var penalized = new HashSet<EdgeId>();
        var factor = penaltyFactor;
        var attempts = 0;
        const int MaxAttempts = 6;

        while (results.Count < count && attempts < MaxAttempts)
        {
            attempts++;
            var found = Search(
                context,
                from,
                to,
                banned: null,
                startEdge: null,
                startCost: 0,
                heuristic: false,
                penalized,
                factor);
            if (found is null)
            {
                break;
            }

            if (results.Any(route => SameEdges(route.Edges, found.Edges)))
            {
                // Штраф оказался мал — усиливаем его и пробуем снова.
                factor *= 10;
                continue;
            }

            var realTime = PrefixCost(context, found.Edges, found.Edges.Count);
            results.Add(new Route(found.Edges, Seconds.Create(realTime), found.Distance));
            foreach (var edge in found.Edges)
            {
                penalized.Add(edge);
            }

            factor = penaltyFactor;
        }

        return results;
    }

    /// <summary>Ближайший узел к точке: для привязки клика по карте.</summary>
    public static NodeId NearestNode(RoadGraph graph, GeoPoint point)
    {
        var best = new NodeId(0);
        var bestDistance = double.PositiveInfinity;

        for (var i = 0; i < graph.NodeCount; i++)
        {
            var distance = GeoMath.DistanceMeters(graph.Position(new NodeId(i)), point);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = new NodeId(i);
            }
        }

        return best;
    }

    private static Route? Search(
        Context context,
        NodeId from,
        NodeId to,
        HashSet<EdgeId>? banned,
        EdgeId? startEdge,
        double startCost,
        bool heuristic,
        HashSet<EdgeId>? penalized = null,
        double penaltyFactor = 1.0)
    {
        var graph = context.Graph;

        if (startEdge is null && from == to)
        {
            return new Route(Array.Empty<EdgeId>(), Seconds.Zero, Meters.Zero);
        }

        var edgeCount = graph.EdgeCount;
        var distance = new double[edgeCount];
        Array.Fill(distance, double.PositiveInfinity);
        var previous = new int[edgeCount];
        Array.Fill(previous, -1);
        var settled = new bool[edgeCount];
        var queue = new PriorityQueue<int, double>();
        var target = graph.Position(to);

        if (startEdge is { } stateEdge)
        {
            distance[stateEdge.Value] = startCost;
            queue.Enqueue(stateEdge.Value, startCost + context.Heuristic(stateEdge.Value, target, heuristic));
        }
        else
        {
            foreach (var index in graph.OutgoingEdges(from))
            {
                var id = new EdgeId(index);
                if (banned?.Contains(id) == true)
                {
                    continue;
                }

                var edge = graph.Edge(id);
                if (context.Passability.IsBlocked(id, edge, out _))
                {
                    continue;
                }

                var time = context.Cost.EdgeTime(edge, context.Scenario.Load).Value;
                if (penalized?.Contains(id) == true)
                {
                    time *= penaltyFactor;
                }

                distance[index] = time;
                queue.Enqueue(index, time + context.Heuristic(index, target, heuristic));
            }
        }

        while (queue.TryDequeue(out var current, out var priority))
        {
            if (settled[current])
            {
                continue;
            }

            if (priority - context.Heuristic(current, target, heuristic) > distance[current] + Epsilon)
            {
                continue;
            }

            settled[current] = true;
            var edge = graph.Edge(new EdgeId(current));

            if (edge.To == to)
            {
                return Build(graph, previous, current, distance[current]);
            }

            foreach (var nextIndex in graph.OutgoingEdges(edge.To))
            {
                var nextId = new EdgeId(nextIndex);
                if (banned?.Contains(nextId) == true)
                {
                    continue;
                }

                var next = graph.Edge(nextId);
                if (context.Passability.IsBlocked(nextId, next, out _))
                {
                    continue;
                }

                var turn = context.Cost.TurnTime(context.Approach(current), context.Departure(nextIndex)).Value;
                var nextTime = context.Cost.EdgeTime(next, context.Scenario.Load).Value;
                if (penalized?.Contains(nextId) == true)
                {
                    nextTime *= penaltyFactor;
                }

                var candidate = distance[current] + turn + nextTime;

                if (candidate + Epsilon < distance[nextIndex])
                {
                    distance[nextIndex] = candidate;
                    previous[nextIndex] = current;
                    queue.Enqueue(nextIndex, candidate + context.Heuristic(nextIndex, target, heuristic));
                }
            }
        }

        return null;
    }

    private static Route Build(RoadGraph graph, int[] previous, int end, double totalTime)
    {
        var edges = new List<EdgeId>();
        var distance = 0.0;

        for (var current = end; current >= 0; current = previous[current])
        {
            var id = new EdgeId(current);
            edges.Add(id);
            distance += graph.Edge(id).Length.Value;
        }

        edges.Reverse();
        return new Route(edges, Seconds.Create(totalTime), Meters.Create(distance));
    }

    private static bool TryAddCandidate(
        List<Route> results,
        List<Route> candidates,
        List<EdgeId> edges,
        double time,
        double distance)
    {
        foreach (var route in results)
        {
            if (SameEdges(route.Edges, edges))
            {
                return false;
            }
        }

        foreach (var route in candidates)
        {
            if (SameEdges(route.Edges, edges))
            {
                return false;
            }
        }

        candidates.Add(new Route(edges, Seconds.Create(time), Meters.Create(distance)));
        return true;
    }

    private static bool SameEdges(IReadOnlyList<EdgeId> left, IReadOnlyList<EdgeId> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var i = 0; i < left.Count; i++)
        {
            if (left[i] != right[i])
            {
                return false;
            }
        }

        return true;
    }

    private static bool SharesPrefix(IReadOnlyList<EdgeId> route, IReadOnlyList<EdgeId> reference, int length)
    {
        for (var i = 0; i < length; i++)
        {
            if (route[i] != reference[i])
            {
                return false;
            }
        }

        return true;
    }

    private static double PrefixCost(Context context, IReadOnlyList<EdgeId> edges, int count)
    {
        var total = 0.0;
        for (var i = 0; i < count && i < edges.Count; i++)
        {
            var id = edges[i];
            var edge = context.Graph.Edge(id);
            if (i > 0)
            {
                total += context.Cost
                    .TurnTime(context.Approach(edges[i - 1].Value), context.Departure(id.Value))
                    .Value;
            }

            total += context.Cost.EdgeTime(edge, context.Scenario.Load).Value;
        }

        return total;
    }

    private static double PrefixDistance(RoadGraph graph, IReadOnlyList<EdgeId> edges, int count)
    {
        var total = 0.0;
        for (var i = 0; i < count && i < edges.Count; i++)
        {
            total += graph.Edge(edges[i]).Length.Value;
        }

        return total;
    }

    /// <summary>Предвычисленные азимуты рёбер и общие для поиска величины.</summary>
    private sealed class Context
    {
        private readonly double[] _approach;
        private readonly double[] _departure;

        private Context(RoadGraph graph, Scenario scenario, CostModel cost)
        {
            Graph = graph;
            Scenario = scenario;
            Cost = cost;
            Passability = new Passability(scenario, cost.HeightClearance);

            _approach = new double[graph.EdgeCount];
            _departure = new double[graph.EdgeCount];
            MaxSpeedMetersPerSecond = cost.VehicleSpeed.MetersPerSecond;

            for (var i = 0; i < graph.EdgeCount; i++)
            {
                var points = graph.Geometry(graph.Edge(new EdgeId(i)));
                if (points.Length >= 2)
                {
                    _approach[i] = GeoMath.BearingDegrees(points[^2], points[^1]);
                    _departure[i] = GeoMath.BearingDegrees(points[0], points[1]);
                }

                MaxSpeedMetersPerSecond = Math.Max(MaxSpeedMetersPerSecond, graph.Edge(new EdgeId(i)).SpeedLimit.MetersPerSecond);
            }
        }

        public RoadGraph Graph { get; }

        public Scenario Scenario { get; }

        public CostModel Cost { get; }

        public Passability Passability { get; }

        public double MaxSpeedMetersPerSecond { get; }

        public double Approach(int edgeIndex) => _approach[edgeIndex];

        public double Departure(int edgeIndex) => _departure[edgeIndex];

        public static Context Build(RoadGraph graph, Scenario scenario, CostModel cost) =>
            new(graph, scenario, cost);

        public double Heuristic(int edgeIndex, GeoPoint target, bool enabled)
        {
            if (!enabled)
            {
                return 0;
            }

            var position = Graph.Position(Graph.Edge(new EdgeId(edgeIndex)).To);
            return GeoMath.DistanceMeters(position, target) / Math.Max(MaxSpeedMetersPerSecond, 1);
        }
    }
}
