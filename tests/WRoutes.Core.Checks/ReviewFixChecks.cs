using WRoutes.Core.Domain;
using WRoutes.Core.Flow;
using WRoutes.Core.Geo;
using WRoutes.Core.Routing;
using WRoutes.Core.Scenarios;
using WRoutes.Core.Units;
using WRoutes.Data.Export;
using WRoutes.Data.Osm;
using WRoutes.Data.Storage;

namespace WRoutes.Core.Checks;

/// <summary>Проверки исправлений по ревью: светофоры, Yen, масса, сценарий, CSV.</summary>
public static class ReviewFixChecks
{
    public static void CountsJunctionSignalOnce()
    {
        var extract = new OsmExtract();
        extract.Nodes[1] = GeoPoint.Create(56.0, 92.0);
        extract.Nodes[2] = GeoPoint.Create(56.001, 92.0);
        extract.Nodes[3] = GeoPoint.Create(56.002, 92.0);
        extract.Signals.Add(2);

        var attributes = new WayAttributes(
            RoadClass.Residential,
            1,
            Kph.Create(60),
            null,
            null,
            EdgeFlags.None,
            OnewayMode.Bidirectional);
        extract.Ways.Add(new RoadWay(10, new long[] { 1, 2 }, attributes));
        extract.Ways.Add(new RoadWay(11, new long[] { 2, 3 }, attributes));

        var (graph, _) = GraphBuilder.Build(extract);
        Check.Equal(4, graph.EdgeCount);

        var total = 0;
        var withSignal = 0;
        for (var i = 0; i < graph.EdgeCount; i++)
        {
            var signals = graph.Edge(new EdgeId(i)).Signals;
            total += signals;
            if (signals > 0)
            {
                withSignal++;
            }
        }

        // Один светофор на узле 2: на двух подъезжающих рёбрах, а не на всех четырёх.
        Check.Equal(2, total);
        Check.Equal(2, withSignal);
    }

    public static void AlternativeTimeMatchesCost()
    {
        var graph = BuildYenGraph();
        var scenario = new Scenario(new Vehicle(Meters.Create(3), Meters.Create(2.5), 10, Kph.Create(60)));
        var cost = new CostModel { VehicleSpeed = Kph.Create(60) };
        var routes = PathFinder.Alternatives(graph, scenario, cost, new NodeId(0), new NodeId(3), 2);

        Check.Equal(2, routes.Count);
        Check.Equal(4, routes[1].Edges.Count);
        foreach (var route in routes)
        {
            var expected = RouteTime(graph, scenario, cost, route);
            Check.Equal(true, Math.Abs(route.Time.Value - expected) < 1e-6);
        }
    }

    public static void PenaltyAlternativesAreDistinctAndRealTime()
    {
        var graph = BuildYenGraph();
        var scenario = new Scenario(new Vehicle(Meters.Create(3), Meters.Create(2.5), 10, Kph.Create(60)));
        var cost = new CostModel { VehicleSpeed = Kph.Create(60) };
        var routes = PathFinder.AlternativesByPenalty(graph, scenario, cost, new NodeId(0), new NodeId(3), 3);

        Check.Equal(2, routes.Count);
        Check.Equal(4, routes[1].Edges.Count);
        foreach (var route in routes)
        {
            var expected = RouteTime(graph, scenario, cost, route);
            Check.Equal(true, Math.Abs(route.Time.Value - expected) < 1e-6);
        }
    }

    public static void RejectsNonFiniteWeight()
    {
        var nan = Check.Throws<CoreException>(() =>
            new Vehicle(Meters.Create(3), Meters.Create(2.5), double.NaN, Kph.Create(60)));
        Check.Equal(ErrorCode.NotFinite, nan.Code);

        var infinity = Check.Throws<CoreException>(() =>
            new Vehicle(Meters.Create(3), Meters.Create(2.5), double.PositiveInfinity, Kph.Create(60)));
        Check.Equal(ErrorCode.NotFinite, infinity.Code);
    }

    public static void ValidatesScenarioAgainstGraph()
    {
        var vehicle = new Vehicle(Meters.Create(3), Meters.Create(2.5), 10, Kph.Create(60));
        var valid = new ScenarioState(
            vehicle,
            0.5,
            new[] { new EdgeId(1) },
            new Dictionary<EdgeId, int> { [new EdgeId(2)] = 300 },
            new NodeId(0),
            new NodeId(9),
            "graph.bin");

        Check.Equal<string?>(null, valid.Validate(10, 10));
        Check.Equal(true, (valid with { From = new NodeId(10) }).Validate(10, 10) is not null);
        Check.Equal(true, (valid with { Blocked = new[] { new EdgeId(10) } }).Validate(10, 10) is not null);
        Check.Equal(true, (valid with { Capacity = new Dictionary<EdgeId, int> { [new EdgeId(2)] = -1 } }).Validate(10, 10) is not null);
    }

    public static void FlowCsvUsesCapacityOverride()
    {
        var builder = new RoadGraphBuilder();
        builder.AddNode(GeoPoint.Create(56.0, 92.0));
        builder.AddNode(GeoPoint.Create(56.001, 92.0));
        builder.AddEdge(
            new NodeId(0),
            new NodeId(1),
            Meters.Create(100),
            Kph.Create(60),
            1,
            0,
            VehiclesPerHour.Create(900),
            null,
            null,
            RoadClass.Primary,
            EdgeFlags.None,
            new[] { GeoPoint.Create(56.0, 92.0), GeoPoint.Create(56.001, 92.0) });
        var graph = builder.Build();

        var scenario = new Scenario(new Vehicle(Meters.Create(3), Meters.Create(2.5), 10, Kph.Create(60)));
        scenario.SetCapacity(new EdgeId(0), VehiclesPerHour.Create(300));
        var solution = new FlowSolution(
            VehiclesPerHour.Create(300),
            Seconds.Create(60),
            Seconds.Create(180),
            new Dictionary<EdgeId, VehiclesPerHour> { [new EdgeId(0)] = VehiclesPerHour.Create(300) },
            Array.Empty<FlowPath>(),
            demandSatisfied: true);

        var csv = Exporter.FlowToCsv(graph, solution, scenario);
        Check.Equal(true, csv.Contains("0,0,1,100,300,300"));
    }

    private static RoadGraph BuildYenGraph()
    {
        var builder = new RoadGraphBuilder();
        var a = GeoPoint.Create(55.7500, 37.6000);
        var b = GeoPoint.Create(55.7520, 37.6000);
        var c = GeoPoint.Create(55.7540, 37.6000);
        var d = GeoPoint.Create(55.7560, 37.6000);
        var e = GeoPoint.Create(55.7550, 37.6030);
        builder.AddNode(a);
        builder.AddNode(b);
        builder.AddNode(c);
        builder.AddNode(d);
        builder.AddNode(e);

        Add(builder, 0, 1, 300, a, b);
        Add(builder, 1, 2, 300, b, c);
        Add(builder, 2, 3, 300, c, d);
        Add(builder, 2, 4, 1000, c, e);
        Add(builder, 4, 3, 1000, e, d);
        return builder.Build();
    }

    private static void Add(RoadGraphBuilder builder, int from, int to, double length, GeoPoint a, GeoPoint b) =>
        builder.AddEdge(
            new NodeId(from),
            new NodeId(to),
            Meters.Create(length),
            Kph.Create(60),
            1,
            0,
            VehiclesPerHour.Create(900),
            null,
            null,
            RoadClass.Primary,
            EdgeFlags.None,
            new[] { a, b });

    private static double RouteTime(RoadGraph graph, Scenario scenario, CostModel cost, Route route)
    {
        var total = 0.0;
        for (var i = 0; i < route.Edges.Count; i++)
        {
            var edge = graph.Edge(route.Edges[i]);
            total += cost.EdgeTime(edge, scenario.Load).Value;
            if (i > 0)
            {
                var previous = graph.Geometry(graph.Edge(route.Edges[i - 1]));
                var current = graph.Geometry(edge);
                var approach = GeoMath.BearingDegrees(previous[^2], previous[^1]);
                var departure = GeoMath.BearingDegrees(current[0], current[1]);
                total += cost.TurnTime(approach, departure).Value;
            }
        }

        return total;
    }
}
