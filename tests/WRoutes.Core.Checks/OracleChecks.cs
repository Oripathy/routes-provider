using System.Globalization;
using System.Text.Json;
using WRoutes.Core.Convoy;
using WRoutes.Core.Domain;
using WRoutes.Core.Flow;
using WRoutes.Core.Geo;
using WRoutes.Core.Routing;
using WRoutes.Core.Scenarios;
using WRoutes.Core.Units;
using WRoutes.Data.Export;
using WRoutes.Data.Storage;

namespace WRoutes.Core.Checks;

/// <summary>
/// Оракульные проверки: ожидания считаются независимо (Флойд, перебор разрезов и путей,
/// формулы колонны, roundtrip случайных графов), а не снимаются с проверяемого кода.
/// </summary>
public static class OracleChecks
{
    public static void HandCalculatedRouteTimeAndPath()
    {
        // Ручной эталон. Загрузка 0.5, скорость машины 60 км/ч:
        //   скорость 60 → 60·(1−0.5·0.5)=45 км/ч=12.5 м/с; скорость 40 → 30 км/ч=8.333… м/с;
        //   светофор +15 с; правый поворот +3 с, левый +10 с, прямо 0 с.
        //
        // Прямой маршрут A→C→B (2800 м, скорость 40, по светофору на каждом ребре):
        //   1400/8.3333 + 15 = 183 с; 1400/8.3333 + 15 = 183 с; прямо 0 с → 366 с.
        // Объезд A→N→P→B (3468 м, скорость 60, без светофоров):
        //   A→N север: 1112/12.5 = 88.96 с;
        //   N→P восток (правый поворот, +3 с): 99.52 + 3 = 102.52 с;
        //   P→B юг (правый поворот, +3 с): 88.96 + 3 = 91.96 с;
        //   итого 88.96 + 102.52 + 91.96 = 283.44 с.
        // Объезд длиннее (3468 > 2800 м), но быстрее (283.44 < 366 с) — выбирается он.
        var builder = new RoadGraphBuilder();
        var a = GeoPoint.Create(56.000, 92.000);
        var b = GeoPoint.Create(56.000, 92.020);
        var c = GeoPoint.Create(56.000, 92.010);
        var n = GeoPoint.Create(56.010, 92.000);
        var p = GeoPoint.Create(56.010, 92.020);
        var nodeA = builder.AddNode(a);
        var nodeB = builder.AddNode(b);
        var nodeC = builder.AddNode(c);
        var nodeN = builder.AddNode(n);
        var nodeP = builder.AddNode(p);

        Add(builder, nodeA, nodeC, a, c, 1400, 40, signals: 1); // ребро 0: A→C
        Add(builder, nodeC, nodeB, c, b, 1400, 40, signals: 1); // ребро 1: C→B
        Add(builder, nodeA, nodeN, a, n, 1112, 60, signals: 0); // ребро 2: A→N
        Add(builder, nodeN, nodeP, n, p, 1244, 60, signals: 0); // ребро 3: N→P
        Add(builder, nodeP, nodeB, p, b, 1112, 60, signals: 0); // ребро 4: P→B
        var graph = builder.Build();

        var scenario = new Scenario(new Vehicle(Meters.Create(3), Meters.Create(2.5), 10, Kph.Create(60)))
        {
            Load = 0.5,
        };
        var cost = new CostModel();
        var route = PathFinder.Shortest(graph, scenario, cost, nodeA, nodeB);

        Check.Equal(true, route is not null);
        Check.Equal(
            true,
            route!.Edges.SequenceEqual(new[] { new EdgeId(2), new EdgeId(3), new EdgeId(4) }));
        Check.Equal(true, Math.Abs(route.Time.Value - 283.44) < 0.01);
        Check.Equal(true, Math.Abs(route.Distance.Value - 3468) < 0.01);

        var aStar = PathFinder.ShortestAStar(graph, scenario, cost, nodeA, nodeB);
        Check.Equal(true, aStar is not null);
        Check.Equal(true, Math.Abs(aStar!.Time.Value - 283.44) < 0.01);
        Check.Equal(true, aStar.Edges.SequenceEqual(route.Edges));
    }

    public static void RandomGraphsDijkstraAStarAndFloyd()
    {
        for (var seed = 1; seed <= 30; seed++)
        {
            var random = new Random(seed * 7919);
            var builder = new RoadGraphBuilder();
            var nodeCount = random.Next(5, 9);
            var positions = new GeoPoint[nodeCount];
            for (var i = 0; i < nodeCount; i++)
            {
                positions[i] = GeoPoint.Create(
                    55.0 + (random.NextDouble() - 0.5) * 0.05,
                    37.0 + (random.NextDouble() - 0.5) * 0.05);
                builder.AddNode(positions[i]);
            }

            for (var from = 0; from < nodeCount; from++)
            {
                for (var to = 0; to < nodeCount; to++)
                {
                    if (from == to || random.NextDouble() > 0.25)
                    {
                        continue;
                    }

                    // Дорога не может быть короче прямой между узлами — иначе эвристика A*
                    // (расстояние / максимальная скорость) перестаёт быть допустимой.
                    var straight = GeoMath.DistanceMeters(positions[from], positions[to]);
                    var length = Math.Max(50 + random.NextDouble() * 2000, straight * 1.2);
                    var speed = 30 + random.Next(0, 6) * 10;
                    builder.AddEdge(
                        new NodeId(from),
                        new NodeId(to),
                        Meters.Create(length),
                        Kph.Create(speed),
                        1,
                        (byte)random.Next(0, 2),
                        VehiclesPerHour.Create(600),
                        null,
                        null,
                        RoadClass.Primary,
                        EdgeFlags.None,
                        new[] { positions[from], positions[to] });
                }
            }

            var graph = builder.Build();
            var scenario = new Scenario(new Vehicle(Meters.Create(3), Meters.Create(2.5), 10, Kph.Create(60)))
            {
                Load = 0.3,
            };
            // Повороты выключены, чтобы Флойд по узлам был корректным оракулом.
            var cost = new CostModel
            {
                TurnStraight = Seconds.Zero,
                TurnRight = Seconds.Zero,
                TurnLeft = Seconds.Zero,
                TurnUturn = Seconds.Zero,
            };

            var n = graph.NodeCount;
            var dist = new double[n, n];
            for (var i = 0; i < n; i++)
            {
                for (var j = 0; j < n; j++)
                {
                    dist[i, j] = i == j ? 0 : double.PositiveInfinity;
                }
            }

            for (var i = 0; i < graph.EdgeCount; i++)
            {
                var edge = graph.Edge(new EdgeId(i));
                var time = cost.EdgeTime(edge, scenario.Load).Value;
                if (time < dist[edge.From.Value, edge.To.Value])
                {
                    dist[edge.From.Value, edge.To.Value] = time;
                }
            }

            for (var k = 0; k < n; k++)
            {
                for (var i = 0; i < n; i++)
                {
                    for (var j = 0; j < n; j++)
                    {
                        var candidate = dist[i, k] + dist[k, j];
                        if (candidate < dist[i, j])
                        {
                            dist[i, j] = candidate;
                        }
                    }
                }
            }

            for (var trial = 0; trial < 4; trial++)
            {
                var from = random.Next(n);
                var to = random.Next(n);
                if (from == to)
                {
                    continue;
                }

                var dijkstra = PathFinder.Shortest(graph, scenario, cost, new NodeId(from), new NodeId(to));
                var aStar = PathFinder.ShortestAStar(graph, scenario, cost, new NodeId(from), new NodeId(to));
                var expected = dist[from, to];

                if (double.IsPositiveInfinity(expected))
                {
                    Check.Equal(true, dijkstra is null);
                    Check.Equal(true, aStar is null);
                    continue;
                }

                Check.Equal(true, dijkstra is not null);
                Check.Equal(true, aStar is not null);
                Check.Equal(true, Math.Abs(dijkstra!.Time.Value - expected) < 1e-6);
                Check.Equal(true, Math.Abs(aStar!.Time.Value - expected) < 1e-6);
            }
        }
    }

    public static void RandomGraphsFlowAgainstOracles()
    {
        for (var seed = 1; seed <= 40; seed++)
        {
            var random = new Random(seed * 3571);
            const int nodeCount = 4;
            const int sink = nodeCount - 1;
            var positions = new[]
            {
                GeoPoint.Create(55.0, 37.0),
                GeoPoint.Create(55.001, 37.0),
                GeoPoint.Create(55.0, 37.001),
                GeoPoint.Create(55.001, 37.001),
            };
            var builder = new RoadGraphBuilder();
            foreach (var point in positions)
            {
                builder.AddNode(point);
            }

            var edgeCount = random.Next(3, 7);
            for (var i = 0; i < edgeCount; i++)
            {
                var from = random.Next(nodeCount);
                var to = random.Next(nodeCount);
                if (from == to)
                {
                    to = (to + 1) % nodeCount;
                }

                var capacity = random.Next(0, 3);
                var baseSeconds = 1 + random.Next(0, 5);
                builder.AddEdge(
                    new NodeId(from),
                    new NodeId(to),
                    Meters.Create(baseSeconds * 100),
                    Kph.Create(36),
                    1,
                    0,
                    VehiclesPerHour.Create(capacity),
                    null,
                    null,
                    RoadClass.Primary,
                    EdgeFlags.None,
                    new[] { positions[from], positions[to] });
            }

            var graph = builder.Build();
            var scenario = new Scenario(new Vehicle(Meters.Create(3), Meters.Create(2.5), 10, Kph.Create(60)));
            var cost = new CostModel();
            var capacities = new int[graph.EdgeCount];
            var times = new double[graph.EdgeCount];
            for (var i = 0; i < graph.EdgeCount; i++)
            {
                var edge = graph.Edge(new EdgeId(i));
                capacities[i] = edge.Capacity.Value;
                times[i] = cost.EdgeTime(edge, 0).Value;
            }

            // Оракул 1: минимальный разрез перебором всех разбиений вершин.
            var minCut = int.MaxValue;
            for (var mask = 0; mask < 1 << nodeCount; mask++)
            {
                if ((mask & 1) == 0 || (mask & (1 << sink)) != 0)
                {
                    continue;
                }

                var cut = 0;
                for (var i = 0; i < graph.EdgeCount; i++)
                {
                    var edge = graph.Edge(new EdgeId(i));
                    var fromIn = (mask >> edge.From.Value & 1) == 1;
                    var toIn = (mask >> edge.To.Value & 1) == 1;
                    if (fromIn && !toIn)
                    {
                        cut += capacities[i];
                    }
                }

                if (cut < minCut)
                {
                    minCut = cut;
                }
            }

            var maxFlow = FlowSolver.MaxFlow(graph, scenario, cost, new NodeId(0), new NodeId(sink));
            Check.Equal(minCut, maxFlow.Value.Value);

            // Оракул 2: перебор всех простых путей и распределений потока по ним.
            var paths = new List<(int[] Edges, int Capacity, double Cost)>();
            var visited = new bool[nodeCount];
            visited[0] = true;
            EnumeratePaths(0, sink, graph, capacities, times, visited, new List<int>(), paths);
            var remaining = (int[])capacities.Clone();
            var best = new Dictionary<int, double> { [0] = 0 };
            Allocate(0, 0, 0, paths, remaining, best);

            var value = maxFlow.Value.Value;
            var minCostFlow = FlowSolver.MinCostMaxFlow(graph, scenario, cost, new NodeId(0), new NodeId(sink));
            Check.Equal(value, minCostFlow.Value.Value);
            Check.Equal(true, best.ContainsKey(value));
            Check.Equal(true, Math.Abs(minCostFlow.TotalCost.Value - best[value]) < 1e-6);

            if (value > 0)
            {
                var demand = FlowSolver.MinCostFlow(graph, scenario, cost, new NodeId(0), new NodeId(sink), value);
                Check.Equal(value, demand.Value.Value);
                Check.Equal(true, demand.DemandSatisfied);
                Check.Equal(true, Math.Abs(demand.TotalCost.Value - best[value]) < 1e-6);

                var above = FlowSolver.MinCostFlow(graph, scenario, cost, new NodeId(0), new NodeId(sink), value + 1);
                Check.Equal(value, above.Value.Value);
                Check.Equal(false, above.DemandSatisfied);
                Check.Equal(true, Math.Abs(above.TotalCost.Value - best[value]) < 1e-6);
            }
        }
    }

    public static void RandomConvoyMatchesIndependentFormula()
    {
        for (var seed = 1; seed <= 25; seed++)
        {
            var random = new Random(seed * 911);
            var cap0 = random.Next(0, 1801);
            var cap1 = random.Next(0, 1801);
            var builder = new RoadGraphBuilder();
            var a = GeoPoint.Create(55.75, 37.60);
            var b = GeoPoint.Create(55.75 + 0.002, 37.60);
            var c = GeoPoint.Create(55.75 + 0.004, 37.60);
            builder.AddNode(a);
            builder.AddNode(b);
            builder.AddNode(c);
            var length0 = 500 + random.NextDouble() * 1500;
            var length1 = 500 + random.NextDouble() * 1500;
            var speed0 = 30 + random.Next(0, 7) * 10;
            var speed1 = 30 + random.Next(0, 7) * 10;
            builder.AddEdge(new NodeId(0), new NodeId(1), Meters.Create(length0), Kph.Create(speed0), 1, 0,
                VehiclesPerHour.Create(cap0), null, null, RoadClass.Primary, EdgeFlags.None, new[] { a, b });
            builder.AddEdge(new NodeId(1), new NodeId(2), Meters.Create(length1), Kph.Create(speed1), 1, 0,
                VehiclesPerHour.Create(cap1), null, null, RoadClass.Primary, EdgeFlags.None, new[] { b, c });
            var graph = builder.Build();

            var vehicles = random.Next(1, 13);
            var headway = random.NextDouble() * 8;
            var load = random.NextDouble();
            var scenario = new Scenario(new Vehicle(Meters.Create(3), Meters.Create(2.5), 10, Kph.Create(60), count: vehicles, headway: Seconds.Create(headway)))
            {
                Load = load,
            };

            int? overrideCapacity = random.Next(0, 3) == 0 ? random.Next(0, 1201) : null;
            if (overrideCapacity is { } overridden)
            {
                scenario.SetCapacity(new EdgeId(0), VehiclesPerHour.Create(overridden));
            }

            var capacities = new[] { overrideCapacity ?? cap0, cap1 };
            var cost = new CostModel();
            var travel = 0.0;
            for (var i = 0; i < 2; i++)
            {
                travel += cost.EdgeTime(graph.Edge(new EdgeId(i)), load).Value;
            }

            var spacing = 0.0;
            var bottleneckEdge = -1;
            var bottleneckCapacity = 0;
            for (var i = 0; i < 2; i++)
            {
                if (vehicles <= 1)
                {
                    continue;
                }

                var legSpacing = Math.Max(headway, 3600.0 / Math.Max(capacities[i], 1));
                if (bottleneckEdge < 0 || legSpacing > spacing)
                {
                    spacing = legSpacing;
                    bottleneckEdge = i;
                    bottleneckCapacity = capacities[i];
                }
            }

            var expectedArrival = travel + (vehicles > 1 ? (vehicles - 1) * spacing : 0);
            var expectedWaiting = vehicles > 1
                ? Math.Max(0, (vehicles - 1) * spacing - (vehicles - 1) * headway)
                : 0;
            var route = new Route(new[] { new EdgeId(0), new EdgeId(1) }, Seconds.Create(travel), Meters.Create(length0 + length1));
            var timeline = ConvoyEstimator.Estimate(graph, route, scenario, cost);

            Check.Equal(true, Math.Abs(timeline.Travel.Value - travel) < 1e-6);
            Check.Equal(true, Math.Abs(timeline.Arrival.Value - expectedArrival) < 1e-6);
            Check.Equal(true, Math.Abs(timeline.Waiting.Value - expectedWaiting) < 1e-6);
            Check.Equal(2, timeline.Legs.Count);
            if (vehicles <= 1)
            {
                Check.Equal(true, timeline.Bottleneck is null);
            }
            else
            {
                Check.Equal(new EdgeId(bottleneckEdge), timeline.Bottleneck!.Value.Edge);
                Check.Equal(bottleneckCapacity, timeline.Bottleneck.Value.Capacity.Value);
                Check.Equal(true, Math.Abs(timeline.Bottleneck.Value.Spacing.Value - spacing) < 1e-6);
            }
        }
    }

    public static void GraphStoreFuzzRoundtrip()
    {
        var random = new Random(577);
        var classes = Enum.GetValues<RoadClass>();
        for (var seed = 1; seed <= 8; seed++)
        {
            var builder = new RoadGraphBuilder();
            var nodeCount = random.Next(3, 9);
            var positions = new GeoPoint[nodeCount];
            var nodeSignals = new byte[nodeCount];
            for (var i = 0; i < nodeCount; i++)
            {
                positions[i] = GeoPoint.Create(
                    56.0 + (random.NextDouble() - 0.5) * 0.02,
                    92.0 + (random.NextDouble() - 0.5) * 0.02);
                nodeSignals[i] = (byte)random.Next(0, 2);
                builder.AddNode(positions[i], nodeSignals[i]);
            }

            var edgeCount = random.Next(nodeCount, nodeCount * 3 + 1);
            for (var i = 0; i < edgeCount; i++)
            {
                var from = random.Next(nodeCount);
                var to = random.Next(nodeCount);
                if (from == to)
                {
                    to = (to + 1) % nodeCount;
                }

                var length = 100 + random.NextDouble() * 2000;
                var speed = random.Next(20, 131);
                var lanes = (byte)random.Next(1, 7);
                var signals = (byte)random.Next(0, 4);
                var capacity = random.Next(100, 4001);
                var maxHeight = random.Next(0, 2) == 0
                    ? (Meters?)null
                    : Meters.Create(Math.Round(2.0 + random.NextDouble() * 4, 1));
                var maxWeight = random.Next(0, 2) == 0
                    ? (double?)null
                    : Math.Round(3.0 + random.NextDouble() * 30, 1);
                var roadClass = classes[random.Next(classes.Length)];
                var flags = (EdgeFlags)random.Next(0, 16);
                var pointCount = random.Next(2, 6);
                var geometry = new GeoPoint[pointCount];
                for (var k = 0; k < pointCount; k++)
                {
                    var t = pointCount == 1 ? 0 : k / (double)(pointCount - 1);
                    geometry[k] = GeoPoint.Create(
                        positions[from].Lat + (positions[to].Lat - positions[from].Lat) * t + (k == 0 || k == pointCount - 1 ? 0 : (random.NextDouble() - 0.5) * 0.0005),
                        positions[from].Lon + (positions[to].Lon - positions[from].Lon) * t + (k == 0 || k == pointCount - 1 ? 0 : (random.NextDouble() - 0.5) * 0.0005));
                }

                builder.AddEdge(
                    new NodeId(from), new NodeId(to), Meters.Create(length), Kph.Create(speed),
                    lanes, signals, VehiclesPerHour.Create(capacity), maxHeight, maxWeight,
                    roadClass, flags, geometry);
            }

            var graph = builder.Build();
            var path = Path.Combine(CheckTemp.Directory(), $"fuzz-{seed}.bin");
            try
            {
                GraphStore.Save(graph, path);
                var loaded = GraphStore.Load(path);
                Check.Equal(graph.NodeCount, loaded.NodeCount);
                Check.Equal(graph.EdgeCount, loaded.EdgeCount);

                for (var i = 0; i < graph.NodeCount; i++)
                {
                    var original = graph.Node(new NodeId(i));
                    var restored = loaded.Node(new NodeId(i));
                    Check.Equal(nodeSignals[i], restored.Signals);
                    Check.Equal(true, Math.Abs(original.Position.Lat - restored.Position.Lat) < 1e-6);
                    Check.Equal(true, Math.Abs(original.Position.Lon - restored.Position.Lon) < 1e-6);
                }

                for (var i = 0; i < graph.EdgeCount; i++)
                {
                    var original = graph.Edge(new EdgeId(i));
                    var restored = loaded.Edge(new EdgeId(i));
                    Check.Equal(original.From, restored.From);
                    Check.Equal(original.To, restored.To);
                    Check.Equal(true, Math.Abs(original.Length.Value - restored.Length.Value) < 0.01);
                    Check.Equal(original.SpeedLimit.Value, restored.SpeedLimit.Value);
                    Check.Equal(original.Lanes, restored.Lanes);
                    Check.Equal(original.Signals, restored.Signals);
                    Check.Equal(original.Capacity.Value, restored.Capacity.Value);
                    Check.Equal(original.MaxHeight?.Value, restored.MaxHeight?.Value);
                    Check.Equal(original.MaxWeight, restored.MaxWeight);
                    Check.Equal(original.Class, restored.Class);
                    Check.Equal(original.Flags, restored.Flags);
                    Check.Equal(original.GeometryPointCount, restored.GeometryPointCount);
                    var originalGeometry = graph.Geometry(original);
                    var restoredGeometry = loaded.Geometry(restored);
                    for (var k = 0; k < originalGeometry.Length; k++)
                    {
                        Check.Equal(true, Math.Abs(originalGeometry[k].Lat - restoredGeometry[k].Lat) < 1e-6);
                        Check.Equal(true, Math.Abs(originalGeometry[k].Lon - restoredGeometry[k].Lon) < 1e-6);
                    }
                }
            }
            finally
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
    }

    public static void ExporterOracleStableUnderCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var builder = new RoadGraphBuilder();
            var a = GeoPoint.Create(56.0, 92.0);
            var b = GeoPoint.Create(56.0, 92.001);
            builder.AddNode(a);
            builder.AddNode(b);
            builder.AddEdge(
                new NodeId(0), new NodeId(1), Meters.Create(100), Kph.Create(60), 1, 0,
                VehiclesPerHour.Create(900), null, null, RoadClass.Primary, EdgeFlags.None, new[] { a, b });
            var graph = builder.Build();
            var route = new Route(new[] { new EdgeId(0) }, Seconds.Create(90), Meters.Create(1500));
            var vehicle = new Vehicle(Meters.Create(3), Meters.Create(2.5), 10, Kph.Create(60), count: 5, headway: Seconds.Create(2));

            var json = Exporter.RouteToGeoJson(graph, route, vehicle, 0.5);
            using var document = JsonDocument.Parse(json);
            var properties = document.RootElement.GetProperty("features")[0].GetProperty("properties");
            Check.Equal(1.5, properties.GetProperty("distanceKm").GetDouble());
            Check.Equal(1.5, properties.GetProperty("timeMin").GetDouble());
            Check.Equal(0.5, properties.GetProperty("load").GetDouble());

            var routesCsv = Exporter.RoutesToCsv(graph, new[] { route });
            Check.Equal(true, routesCsv.Contains("1,1.5,1.5,1"));

            var flow = new FlowSolution(
                VehiclesPerHour.Create(300), Seconds.Zero, Seconds.Zero,
                new Dictionary<EdgeId, VehiclesPerHour> { [new EdgeId(0)] = VehiclesPerHour.Create(300) },
                Array.Empty<FlowPath>(), true);
            var scenario = new Scenario(vehicle);
            scenario.SetCapacity(new EdgeId(0), VehiclesPerHour.Create(300));
            Check.Equal(true, Exporter.FlowToCsv(graph, flow, scenario).Contains("0,0,1,100,300,300"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    private static void EnumeratePaths(
        int node,
        int sink,
        RoadGraph graph,
        int[] capacities,
        double[] times,
        bool[] visited,
        List<int> edgePath,
        List<(int[] Edges, int Capacity, double Cost)> paths)
    {
        if (node == sink)
        {
            var edges = edgePath.ToArray();
            var capacity = int.MaxValue;
            var cost = 0.0;
            foreach (var id in edges)
            {
                capacity = Math.Min(capacity, capacities[id]);
                cost += times[id];
            }

            if (capacity > 0)
            {
                paths.Add((edges, capacity, cost));
            }

            return;
        }

        foreach (var index in graph.OutgoingEdges(new NodeId(node)))
        {
            var edge = graph.Edge(new EdgeId(index));
            if (capacities[index] <= 0 || visited[edge.To.Value])
            {
                continue;
            }

            visited[edge.To.Value] = true;
            edgePath.Add(index);
            EnumeratePaths(edge.To.Value, sink, graph, capacities, times, visited, edgePath, paths);
            edgePath.RemoveAt(edgePath.Count - 1);
            visited[edge.To.Value] = false;
        }
    }

    private static void Add(
        RoadGraphBuilder builder,
        NodeId from,
        NodeId to,
        GeoPoint a,
        GeoPoint b,
        double lengthMeters,
        double speedKph,
        byte signals)
    {
        builder.AddEdge(
            from,
            to,
            Meters.Create(lengthMeters),
            Kph.Create(speedKph),
            lanes: 1,
            signals,
            VehiclesPerHour.Create(900),
            maxHeight: null,
            maxWeight: null,
            RoadClass.Primary,
            EdgeFlags.None,
            new[] { a, b });
    }

    private static void Allocate(
        int pathIndex,
        int totalFlow,
        double totalCost,
        List<(int[] Edges, int Capacity, double Cost)> paths,
        int[] remaining,
        Dictionary<int, double> best)
    {
        if (pathIndex == paths.Count)
        {
            if (!best.TryGetValue(totalFlow, out var current) || totalCost < current)
            {
                best[totalFlow] = totalCost;
            }

            return;
        }

        var (edges, capacity, cost) = paths[pathIndex];
        var max = capacity;
        foreach (var edge in edges)
        {
            max = Math.Min(max, remaining[edge]);
        }

        for (var amount = 0; amount <= max; amount++)
        {
            if (amount > 0)
            {
                foreach (var edge in edges)
                {
                    remaining[edge]--;
                }
            }

            Allocate(pathIndex + 1, totalFlow + amount, totalCost + amount * cost, paths, remaining, best);
        }

        if (max > 0)
        {
            foreach (var edge in edges)
            {
                remaining[edge] += max;
            }
        }
    }
}
