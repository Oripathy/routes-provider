using WRoutes.Core.Domain;
using WRoutes.Core.Routing;
using WRoutes.Core.Scenarios;
using WRoutes.Core.Units;

namespace WRoutes.Core.Flow;

/// <summary>
/// Пропускная способность: максимальный поток (Dinic) и поток минимальной стоимости
/// (последовательные кратчайшие пути с потенциалами).
/// <para>
/// Сеть строится по дорожным рёбрам: вершины — перекрёстки, дуги — участки, ёмкость —
/// авт/ч, стоимость — время проезда. Штрафы за поворот в потоке не учитываются:
/// иначе состояние пришлось бы вести по рёбрам, и сеть выросла бы на порядок.
/// </para>
/// </summary>
public static class FlowSolver
{
    /// <summary>Сколько маршрутов максимум разложить, чтобы не взрывать память.</summary>
    private const int MaxDecomposedPaths = 2_000;

    /// <summary>Максимальный поток без учёта стоимости проезда.</summary>
    public static FlowSolution MaxFlow(RoadGraph graph, Scenario scenario, CostModel cost, NodeId source, NodeId sink) =>
        Solve(graph, scenario, cost, source, sink, demand: null, useCost: false);

    /// <summary>Максимальный поток, среди всех максимальных — самый дешёвый.</summary>
    public static FlowSolution MinCostMaxFlow(RoadGraph graph, Scenario scenario, CostModel cost, NodeId source, NodeId sink) =>
        Solve(graph, scenario, cost, source, sink, demand: null, useCost: true);

    /// <summary>Поток заданной величины минимальной стоимости.</summary>
    public static FlowSolution MinCostFlow(
        RoadGraph graph,
        Scenario scenario,
        CostModel cost,
        NodeId source,
        NodeId sink,
        int demand) =>
        Solve(graph, scenario, cost, source, sink, demand, useCost: true);

    private static FlowSolution Solve(
        RoadGraph graph,
        Scenario scenario,
        CostModel cost,
        NodeId source,
        NodeId sink,
        int? demand,
        bool useCost)
    {
        if (source == sink)
        {
            return Empty();
        }

        var passability = new Passability(scenario, cost.HeightClearance);
        var network = Build(graph, scenario, cost, passability);

        var flow = useCost
            ? MinCostFlowInternal(network, source.Value, sink.Value, demand)
            : Dinic(network, source.Value, sink.Value);

        var perEdge = new Dictionary<EdgeId, VehiclesPerHour>();
        var totalCost = 0.0;

        for (var arc = 0; arc < network.To.Count; arc++)
        {
            if (network.Edge[arc] < 0)
            {
                continue;
            }

            var used = network.OriginalCapacity[arc] - network.Capacity[arc];
            if (used <= 0)
            {
                continue;
            }

            var id = new EdgeId(network.Edge[arc]);
            perEdge[id] = VehiclesPerHour.Create(used);
            totalCost += used * network.Cost[arc];
        }

        var paths = Decompose(network, source.Value, sink.Value);
        var average = flow > 0 ? totalCost / flow : 0;
        var satisfied = demand is null || flow >= demand.Value;

        return new FlowSolution(
            VehiclesPerHour.Create(flow),
            Seconds.Create(average),
            Seconds.Create(totalCost),
            perEdge,
            paths,
            satisfied);
    }

    private static FlowSolution Empty() => new(
        VehiclesPerHour.Create(0),
        Seconds.Zero,
        Seconds.Zero,
        new Dictionary<EdgeId, VehiclesPerHour>(),
        Array.Empty<FlowPath>(),
        demandSatisfied: true);

    private static Network Build(RoadGraph graph, Scenario scenario, CostModel cost, Passability passability)
    {
        var network = new Network(graph.NodeCount);

        for (var i = 0; i < graph.EdgeCount; i++)
        {
            var id = new EdgeId(i);
            var edge = graph.Edge(id);
            if (passability.IsBlocked(id, edge, out _))
            {
                continue;
            }

            var capacity = passability.Capacity(id, edge).Value;
            if (capacity <= 0)
            {
                continue;
            }

            var time = cost.EdgeTime(edge, scenario.Load).Value;
            network.AddArc(edge.From.Value, edge.To.Value, capacity, time, i);
        }

        return network;
    }

    /// <summary>Dinic: слоистая сеть и блокирующий поток.</summary>
    private static int Dinic(Network network, int source, int sink)
    {
        var level = new int[network.NodeCount];
        var iter = new int[network.NodeCount];
        var flow = 0;

        while (BuildLevels(network, source, sink, level))
        {
            Array.Fill(iter, 0);
            int pushed;
            while ((pushed = Send(network, source, sink, int.MaxValue, level, iter)) > 0)
            {
                flow += pushed;
            }
        }

        return flow;
    }

    private static bool BuildLevels(Network network, int source, int sink, int[] level)
    {
        Array.Fill(level, -1);
        level[source] = 0;
        var queue = new Queue<int>();
        queue.Enqueue(source);

        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            foreach (var arc in network.Adjacency[node])
            {
                var next = network.To[arc];
                if (network.Capacity[arc] > 0 && level[next] < 0)
                {
                    level[next] = level[node] + 1;
                    queue.Enqueue(next);
                }
            }
        }

        return level[sink] >= 0;
    }

    private static int Send(Network network, int node, int sink, int pushed, int[] level, int[] iter)
    {
        if (node == sink)
        {
            return pushed;
        }

        for (; iter[node] < network.Adjacency[node].Count; iter[node]++)
        {
            var arc = network.Adjacency[node][iter[node]];
            var next = network.To[arc];

            if (network.Capacity[arc] <= 0 || level[next] != level[node] + 1)
            {
                continue;
            }

            var sent = Send(network, next, sink, Math.Min(pushed, network.Capacity[arc]), level, iter);
            if (sent == 0)
            {
                continue;
            }

            network.Capacity[arc] -= sent;
            network.Capacity[network.Reverse[arc]] += sent;
            return sent;
        }

        return 0;
    }

    /// <summary>Поток минимальной стоимости: кратчайшие пути с потенциалами.</summary>
    private static int MinCostFlowInternal(Network network, int source, int sink, int? demand)
    {
        var count = network.NodeCount;
        var potential = new double[count];
        var distance = new double[count];
        var previous = new int[count];
        var flow = 0;

        while (true)
        {
            if (demand is { } target && flow >= target)
            {
                break;
            }

            Array.Fill(distance, double.PositiveInfinity);
            Array.Fill(previous, -1);
            distance[source] = 0;

            var queue = new PriorityQueue<int, double>();
            queue.Enqueue(source, 0);

            while (queue.TryDequeue(out var node, out var value))
            {
                if (value > distance[node] + 1e-9)
                {
                    continue;
                }

                foreach (var arc in network.Adjacency[node])
                {
                    if (network.Capacity[arc] <= 0)
                    {
                        continue;
                    }

                    var next = network.To[arc];
                    var reduced = network.Cost[arc] + potential[node] - potential[next];
                    if (reduced < 0)
                    {
                        reduced = 0; // погрешность double, отрицательных дуг в исходной сети нет
                    }

                    var candidate = value + reduced;
                    if (candidate + 1e-9 < distance[next])
                    {
                        distance[next] = candidate;
                        previous[next] = arc;
                        queue.Enqueue(next, candidate);
                    }
                }
            }

            if (double.IsPositiveInfinity(distance[sink]))
            {
                break;
            }

            for (var i = 0; i < count; i++)
            {
                if (!double.IsPositiveInfinity(distance[i]))
                {
                    potential[i] += distance[i];
                }
            }

            var push = demand is { } rest ? rest - flow : int.MaxValue;
            for (var node = sink; node != source; node = network.To[network.Reverse[previous[node]]])
            {
                push = Math.Min(push, network.Capacity[previous[node]]);
            }

            if (push <= 0)
            {
                break;
            }

            for (var node = sink; node != source; node = network.To[network.Reverse[previous[node]]])
            {
                var arc = previous[node];
                network.Capacity[arc] -= push;
                network.Capacity[network.Reverse[arc]] += push;
            }

            flow += push;
        }

        return flow;
    }

    /// <summary>Раскладывает поток на маршруты: пока есть положительный поток, вычитаем путь.</summary>
    private static IReadOnlyList<FlowPath> Decompose(Network network, int source, int sink)
    {
        var remaining = new int[network.To.Count];
        for (var arc = 0; arc < network.To.Count; arc++)
        {
            remaining[arc] = network.Edge[arc] >= 0
                ? network.OriginalCapacity[arc] - network.Capacity[arc]
                : 0;
        }

        var paths = new List<FlowPath>();
        var previous = new int[network.NodeCount];

        while (paths.Count < MaxDecomposedPaths)
        {
            Array.Fill(previous, -1);
            var queue = new Queue<int>();
            queue.Enqueue(source);
            previous[source] = -2;

            while (queue.Count > 0 && previous[sink] == -1)
            {
                var node = queue.Dequeue();
                foreach (var arc in network.Adjacency[node])
                {
                    if (remaining[arc] <= 0 || previous[network.To[arc]] != -1)
                    {
                        continue;
                    }

                    previous[network.To[arc]] = arc;
                    queue.Enqueue(network.To[arc]);
                }
            }

            if (previous[sink] == -1)
            {
                break;
            }

            var push = int.MaxValue;
            for (var node = sink; node != source; node = network.To[network.Reverse[previous[node]]])
            {
                push = Math.Min(push, remaining[previous[node]]);
            }

            var edges = new List<EdgeId>();
            for (var node = sink; node != source; node = network.To[network.Reverse[previous[node]]])
            {
                var arc = previous[node];
                remaining[arc] -= push;
                edges.Add(new EdgeId(network.Edge[arc]));
            }

            edges.Reverse();
            paths.Add(new FlowPath(edges, VehiclesPerHour.Create(push)));
        }

        return paths;
    }

    /// <summary>Остаточная сеть: прямые дуги и парные обратные.</summary>
    private sealed class Network
    {
        public Network(int nodeCount)
        {
            NodeCount = nodeCount;
            Adjacency = new List<int>[nodeCount];
            for (var i = 0; i < nodeCount; i++)
            {
                Adjacency[i] = new List<int>();
            }
        }

        public int NodeCount { get; }

        public List<int> To { get; } = new();

        public List<int> Capacity { get; } = new();

        public List<int> OriginalCapacity { get; } = new();

        public List<double> Cost { get; } = new();

        public List<int> Reverse { get; } = new();

        public List<int> Edge { get; } = new();

        public List<int>[] Adjacency { get; }

        public void AddArc(int from, int to, int capacity, double cost, int edgeId)
        {
            var index = To.Count;

            To.Add(to);
            Capacity.Add(capacity);
            OriginalCapacity.Add(capacity);
            Cost.Add(cost);
            Reverse.Add(index + 1);
            Edge.Add(edgeId);

            To.Add(from);
            Capacity.Add(0);
            OriginalCapacity.Add(0);
            Cost.Add(-cost);
            Reverse.Add(index);
            Edge.Add(-1);

            Adjacency[from].Add(index);
            Adjacency[to].Add(index + 1);
        }
    }
}
