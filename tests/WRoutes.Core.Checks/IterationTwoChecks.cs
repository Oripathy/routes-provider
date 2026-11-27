using WRoutes.Core.Domain;
using WRoutes.Core.Routing;
using WRoutes.Core.Scenarios;
using WRoutes.Core.Units;

namespace WRoutes.Core.Checks;

/// <summary>Проверки формулы времени и штрафов за поворот.</summary>
public static class CostChecks
{
    public static void ComputesEdgeTime()
    {
        var cost = new CostModel();

        Check.Equal(60.0, Math.Round(cost.EdgeTime(Edge(signals: 0), 0).Value, 3));
        Check.Equal(90.0, Math.Round(cost.EdgeTime(Edge(signals: 2), 0).Value, 3));
    }

    public static void SlowsDownUnderLoad()
    {
        var cost = new CostModel();
        var edge = Edge(signals: 0);

        Check.Equal(120.0, Math.Round(cost.EdgeTime(edge, 1).Value, 3));
        Check.Equal(80.0, Math.Round(cost.EdgeTime(edge, 0.5).Value, 3));
    }

    public static void AppliesTurnPenalties()
    {
        var cost = new CostModel();

        Check.Equal(0.0, cost.TurnTime(0, 10).Value);
        Check.Equal(3.0, cost.TurnTime(0, 90).Value);
        Check.Equal(10.0, cost.TurnTime(90, 0).Value);
        Check.Equal(25.0, cost.TurnTime(0, 180).Value);
        Check.Equal(0.0, cost.TurnTime(350, 10).Value);
    }

    public static void RespectsVehicleSpeed()
    {
        var cost = new CostModel { VehicleSpeed = Kph.Create(30) };
        Check.Equal(120.0, Math.Round(cost.EdgeTime(Edge(signals: 0), 0).Value, 3));
    }

    private static Edge Edge(byte signals) => new(
        new NodeId(0),
        new NodeId(1),
        Meters.Create(1000),
        Kph.Create(60),
        Lanes: 1,
        signals,
        VehiclesPerHour.Create(900),
        MaxHeight: null,
        MaxWeight: null,
        RoadClass.Primary,
        EdgeFlags.None,
        FirstGeometryPoint: 0,
        GeometryPointCount: 2);
}

/// <summary>Проверки проходимости: высота, масса, перекрытие, ёмкость.</summary>
public static class PassabilityChecks
{
    public static void BlocksByHeightWithClearance()
    {
        var low = EdgeWithLimit(maxHeight: 3.2);
        var id = new EdgeId(0);

        var tall = new Passability(new Scenario(Vehicle(3.4)));
        Check.Equal(true, tall.IsBlocked(id, low, out var reason));
        Check.Equal(BlockKind.HeightLimit, reason.Kind);

        var borderline = new Passability(new Scenario(Vehicle(3.0)));
        Check.Equal(true, borderline.IsBlocked(id, low, out _));

        var fits = new Passability(new Scenario(Vehicle(2.8)));
        Check.Equal(false, fits.IsBlocked(id, low, out _));
    }

    public static void BlocksByWeightAndDestroy()
    {
        var heavyRoad = EdgeWithLimit(maxWeight: 20);
        var id = new EdgeId(5);

        var heavy = new Passability(new Scenario(Vehicle(weightTonnes: 25)));
        Check.Equal(true, heavy.IsBlocked(id, heavyRoad, out var reason));
        Check.Equal(BlockKind.WeightLimit, reason.Kind);

        var scenario = new Scenario(Vehicle());
        scenario.Block(id);
        var blocked = new Passability(scenario);
        Check.Equal(true, blocked.IsBlocked(id, heavyRoad, out var destroyed));
        Check.Equal(BlockKind.Destroyed, destroyed.Kind);
    }

    public static void AppliesCapacityOverride()
    {
        var scenario = new Scenario(Vehicle());
        var edge = EdgeWithLimit();
        var id = new EdgeId(2);
        var passability = new Passability(scenario);

        Check.Equal(900, passability.Capacity(id, edge).Value);

        scenario.SetCapacity(id, VehiclesPerHour.Create(300));
        Check.Equal(300, passability.Capacity(id, edge).Value);

        scenario.ClearCapacity(id);
        Check.Equal(900, passability.Capacity(id, edge).Value);
    }

    public static void RejectsInvalidScenario()
    {
        Check.Equal(
            ErrorCode.InvalidScenario,
            Check.Throws<CoreException>(() => _ = new Scenario(Vehicle()) { Load = 1.5 }).Code);
        Check.Equal(
            ErrorCode.InvalidScenario,
            Check.Throws<CoreException>(() => _ = new Vehicle(Meters.Zero, Meters.Create(2), 10, Kph.Create(60))).Code);
        Check.Equal(
            ErrorCode.InvalidScenario,
            Check.Throws<CoreException>(() => _ = new Vehicle(Meters.Create(3), Meters.Create(2), 10, Kph.Create(60), count: 0)).Code);
    }

    private static Vehicle Vehicle(double height = 3.0, double weightTonnes = 10) =>
        new(Meters.Create(height), Meters.Create(2.5), weightTonnes, Kph.Create(80));

    private static Edge EdgeWithLimit(double? maxHeight = null, double? maxWeight = null) => new(
        new NodeId(0),
        new NodeId(1),
        Meters.Create(1000),
        Kph.Create(60),
        Lanes: 1,
        Signals: 0,
        VehiclesPerHour.Create(900),
        maxHeight is null ? null : Meters.Create(maxHeight.Value),
        maxWeight,
        RoadClass.Primary,
        EdgeFlags.None,
        FirstGeometryPoint: 0,
        GeometryPointCount: 2);
}

/// <summary>Проверки маршрутизации: короткий путь, объезд по высоте, перекрытие, альтернативы.</summary>
public static class RouteChecks
{
    public static void FindsShortestRoute()
    {
        var (graph, a, b, _, _) = BuildGraph();
        var route = PathFinder.Shortest(graph, Scenario(), new CostModel(), a, b);

        Check.Equal(true, route is not null);
        Check.Equal(1, route!.Edges.Count);
        Check.Equal(1000.0, Math.Round(route.Distance.Value, 0));
    }

    public static void DetoursAroundLowBridge()
    {
        var (graph, a, b, _, _) = BuildGraph();
        var tall = new Scenario(new Vehicle(Meters.Create(3.4), Meters.Create(2.5), 10, Kph.Create(60)));

        var route = PathFinder.Shortest(graph, tall, new CostModel(), a, b);

        Check.Equal(true, route is not null);
        Check.Equal(3, route!.Edges.Count);
        Check.Equal(3000.0, Math.Round(route.Distance.Value, 0));
    }

    public static void DetoursAroundBlockedEdge()
    {
        var (graph, a, b, _, _) = BuildGraph();
        var scenario = Scenario();
        scenario.Block(new EdgeId(0));

        var route = PathFinder.Shortest(graph, scenario, new CostModel(), a, b);
        Check.Equal(3, route!.Edges.Count);
    }

    public static void AStarMatchesDijkstra()
    {
        var (graph, a, b, _, _) = BuildGraph();
        var cost = new CostModel();
        var scenario = Scenario();

        var dijkstra = PathFinder.Shortest(graph, scenario, cost, a, b)!;
        var astar = PathFinder.ShortestAStar(graph, scenario, cost, a, b)!;

        Check.Equal(Math.Round(dijkstra.Time.Value, 6), Math.Round(astar.Time.Value, 6));
    }

    public static void ReturnsAlternatives()
    {
        var (graph, a, b, _, _) = BuildGraph();
        var routes = PathFinder.Alternatives(graph, Scenario(), new CostModel(), a, b, 2);

        Check.Equal(2, routes.Count);
        Check.Equal(true, routes[0].Distance.Value < routes[1].Distance.Value);
        Check.Equal(true, routes[0].Time.Value <= routes[1].Time.Value);
    }

    public static void ReturnsNothingWhenUnreachable()
    {
        var (graph, a, b, _, _) = BuildGraph();
        var scenario = Scenario();
        scenario.Block(new EdgeId(0));
        scenario.Block(new EdgeId(2));
        scenario.Block(new EdgeId(3));
        scenario.Block(new EdgeId(4));

        Check.Equal(true, PathFinder.Shortest(graph, scenario, new CostModel(), a, b) is null);
    }

    public static void FindsNearestNode()
    {
        var (graph, _, _, c, _) = BuildGraph();
        var nearest = PathFinder.NearestNode(graph, GeoPoint.Create(56.009, 92.001));
        Check.Equal(c, nearest);
    }

    private static Scenario Scenario() =>
        new(new Vehicle(Meters.Create(2.0), Meters.Create(2.5), 10, Kph.Create(60)));

    private static (RoadGraph Graph, NodeId A, NodeId B, NodeId C, NodeId D) BuildGraph()
    {
        var builder = new RoadGraphBuilder();
        var pa = GeoPoint.Create(56.0, 92.0);
        var pb = GeoPoint.Create(56.0, 92.02);
        var pc = GeoPoint.Create(56.01, 92.0);
        var pd = GeoPoint.Create(56.01, 92.02);

        var a = builder.AddNode(pa);
        var b = builder.AddNode(pb);
        var c = builder.AddNode(pc);
        var d = builder.AddNode(pd);

        // Короткий маршрут через низкий мост: A -> B.
        Add(builder, a, b, pa, pb, maxHeight: 3.2);
        Add(builder, b, a, pb, pa, maxHeight: 3.2);

        // Объезд: A -> C -> D -> B.
        Add(builder, a, c, pa, pc);
        Add(builder, c, d, pc, pd);
        Add(builder, d, b, pd, pb);

        // Обратные направления объезда.
        Add(builder, c, a, pc, pa);
        Add(builder, d, c, pd, pc);
        Add(builder, b, d, pb, pd);

        return (builder.Build(), a, b, c, d);
    }

    private static void Add(
        RoadGraphBuilder builder,
        NodeId from,
        NodeId to,
        GeoPoint fromPoint,
        GeoPoint toPoint,
        double? maxHeight = null)
    {
        builder.AddEdge(
            from,
            to,
            Meters.Create(1000),
            Kph.Create(60),
            lanes: 1,
            signals: 0,
            VehiclesPerHour.Create(900),
            maxHeight is null ? null : Meters.Create(maxHeight.Value),
            maxWeight: null,
            RoadClass.Primary,
            EdgeFlags.None,
            new[] { fromPoint, toPoint });
    }
}

/// <summary>Проверка, что светофор на промежуточном узле попадает в ребро.</summary>
public static class SignalChecks
{
    public static void CountsIntermediateTrafficSignal()
    {
        var extract = new Data.Osm.OsmExtract();
        extract.Nodes[1] = GeoPoint.Create(56.0, 92.0);
        extract.Nodes[2] = GeoPoint.Create(56.001, 92.0);
        extract.Nodes[3] = GeoPoint.Create(56.002, 92.0);
        extract.Signals.Add(2);
        extract.Ways.Add(new Data.Osm.RoadWay(
            10,
            new long[] { 1, 2, 3 },
            new Data.Osm.WayAttributes(
                RoadClass.Residential,
                Lanes: 1,
                Kph.Create(60),
                MaxHeight: null,
                MaxWeight: null,
                EdgeFlags.None,
                Data.Osm.OnewayMode.Bidirectional)));

        var (graph, _) = Data.Osm.GraphBuilder.Build(extract);
        var forward = graph.Edge(new EdgeId(0));
        var backward = graph.Edge(new EdgeId(1));

        Check.Equal(1, forward.Signals);
        Check.Equal(1, backward.Signals);
        Check.Equal(2, graph.EdgeCount);
    }
}
