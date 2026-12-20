using WRoutes.Core;
using WRoutes.Core.Convoy;
using WRoutes.Core.Domain;
using WRoutes.Core.Flow;
using WRoutes.Core.Geo;
using WRoutes.Core.Routing;
using WRoutes.Core.Scenarios;
using WRoutes.Core.Units;

namespace WRoutes.Core.Checks;

/// <summary>Расширенное покрытие Core: единицы, геометрия, стоимость, проходимость, маршруты, колонна, поток.</summary>
public static class CoreCoverageChecks
{
    public static void UnitsRejectInvalidAndAllowZero()
    {
        Check.Equal(ErrorCode.Negative, Check.Throws<CoreException>(() => Meters.Create(-1)).Code);
        Check.Equal(ErrorCode.Negative, Check.Throws<CoreException>(() => Seconds.Create(-0.1)).Code);
        Check.Equal(ErrorCode.Negative, Check.Throws<CoreException>(() => Kph.Create(-5)).Code);
        Check.Equal(ErrorCode.NotFinite, Check.Throws<CoreException>(() => Kph.Create(double.NaN)).Code);
        Check.Equal(ErrorCode.NotFinite, Check.Throws<CoreException>(() => Meters.Create(double.NegativeInfinity)).Code);
        Check.Equal(ErrorCode.NotFinite, Check.Throws<CoreException>(() => Seconds.Create(double.PositiveInfinity)).Code);
        Check.Equal(ErrorCode.NotFinite, Check.Throws<CoreException>(() => GeoPoint.Create(double.NaN, 0)).Code);
        Check.Equal(ErrorCode.OutOfRange, Check.Throws<CoreException>(() => GeoPoint.Create(0, 181)).Code);

        Check.Equal(0.0, Meters.Zero.Value);
        Check.Equal(0.0, Seconds.Zero.Value);
        Check.Equal(0, VehiclesPerHour.Create(0).Value);
        Check.Equal(5.0, (Meters.Create(2) + Meters.Create(3)).Value);
        Check.Equal(90.0, (Seconds.Create(30) + Seconds.Create(60)).Value);
        Check.Equal(3600, VehiclesPerHour.Create(3600).Value);
    }

    public static void GeoMathDistancePathAndBearings()
    {
        var a = GeoPoint.Create(0, 0);
        var b = GeoPoint.Create(0, 1);
        var distance = GeoMath.DistanceMeters(a, b);
        Check.Equal(true, distance is > 111000 and < 111500);
        Check.Equal(0.0, GeoMath.DistanceMeters(a, a));

        var half = GeoPoint.Create(0, 0.5);
        var path = GeoMath.PathLengthMeters(new[] { a, half, b });
        Check.Equal(true, Math.Abs(path - 2 * GeoMath.DistanceMeters(a, half)) < 1);
        Check.Equal(0.0, GeoMath.PathLengthMeters(Array.Empty<GeoPoint>()));

        var north = GeoMath.BearingDegrees(GeoPoint.Create(55, 37), GeoPoint.Create(55.001, 37));
        var east = GeoMath.BearingDegrees(GeoPoint.Create(55, 37), GeoPoint.Create(55, 37.001));
        var south = GeoMath.BearingDegrees(GeoPoint.Create(55, 37), GeoPoint.Create(54.999, 37));
        var west = GeoMath.BearingDegrees(GeoPoint.Create(55, 37), GeoPoint.Create(55, 36.999));
        Check.Equal(true, north < 0.5 || north > 359.5);
        Check.Equal(true, Math.Abs(east - 90) < 0.5);
        Check.Equal(true, Math.Abs(south - 180) < 0.5);
        Check.Equal(true, Math.Abs(west - 270) < 0.5);
    }

    public static void SimplifyHandlesShortLinesAndTolerance()
    {
        var a = GeoPoint.Create(0, 0);
        var b = GeoPoint.Create(0, 0.00004);
        var bump = GeoPoint.Create(0.00002, 0);
        var line = new[] { a, bump, b };

        Check.Equal(0, GeoMath.Simplify(Array.Empty<GeoPoint>(), 2).Count);
        Check.Equal(1, GeoMath.Simplify(new[] { a }, 2).Count);
        Check.Equal(2, GeoMath.Simplify(new[] { a, b }, 2).Count);
        Check.Equal(2, GeoMath.Simplify(line, 5).Count);
        Check.Equal(3, GeoMath.Simplify(line, 1).Count);
    }

    public static void WorldMercatorRoundTrips()
    {
        var point = GeoPoint.Create(56.01, 92.87);
        var (x, y) = WorldMercator.FromGeo(point);
        var back = WorldMercator.ToGeo(x, y);
        Check.Equal(true, Math.Abs(back.Lat - point.Lat) < 1e-9);
        Check.Equal(true, Math.Abs(back.Lon - point.Lon) < 1e-9);
        Check.Equal(0.0, WorldMercator.FromGeo(GeoPoint.Create(0, 0)).X);
        Check.Equal(true, Math.Abs(WorldMercator.ToGeo(WorldMercator.MaxExtent, 0).Lon - 180) < 1e-9);
    }

    public static void MapStyleLoaderResolvesTemplatesAndOverrides()
    {
        var directory = Path.Combine(CheckTemp.Directory(), "map-style-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(
                Path.Combine(directory, "style.template.json"),
                "{\"tiles\":\"__TILES__\",\"glyphs\":\"__GLYPHS__\",\"sprite\":\"__SPRITE__\"}");

            var light = MapStyleLoader.ResolveFrom(directory, false, null);
            Check.Equal(true, light.Contains("/tiles/{z}/{x}/{y}.pbf"));
            Check.Equal(true, light.Contains("/glyphs"));
            Check.Equal(true, light.Contains("/sprites/ofm"));
            Check.Equal(false, light.Contains("__"));

            // Тёмного шаблона нет — используется светлый.
            Check.Equal(light, MapStyleLoader.ResolveFrom(directory, true, null));

            File.WriteAllText(Path.Combine(directory, "style.dark.template.json"), "{\"dark\":\"__SPRITE__\"}");
            Check.Equal(true, MapStyleLoader.ResolveFrom(directory, true, null).Contains("/sprites/ofm"));

            Check.Equal("https://example/style.json", MapStyleLoader.ResolveFrom(directory, true, "https://example/style.json"));
            Check.Equal("custom.json", MapStyleLoader.Resolve(false, "custom.json"));

            var missing = Path.Combine(CheckTemp.Directory(), "no-map-" + Guid.NewGuid().ToString("N"));
            Check.Equal(MapStyleLoader.OnlineFallback, MapStyleLoader.ResolveFrom(missing, false, null));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    public static void CostModelTurnsAndThresholds()
    {
        var cost = new CostModel();
        Check.Equal(0.0, cost.TurnTime(10, 35).Value);
        Check.Equal(3.0, cost.TurnTime(10, 50).Value);
        Check.Equal(10.0, cost.TurnTime(10, -30).Value);
        Check.Equal(25.0, cost.TurnTime(10, 190).Value);
        Check.Equal(25.0, cost.TurnTime(10, -170).Value);
        Check.Equal(3.0, cost.TurnTime(350, 30).Value);
        Check.Equal(10.0, cost.TurnTime(30, 350).Value);
    }

    public static void CostModelEdgeTimeLoadSignalsAndMinimumSpeed()
    {
        var cost = new CostModel();
        var edge = Edge(length: 1000, speed: 60, signals: 0);
        Check.Equal(60.0, Math.Round(cost.EdgeTime(edge, 0).Value, 3));
        Check.Equal(120.0, Math.Round(cost.EdgeTime(edge, 1).Value, 3));
        Check.Equal(90.0, Math.Round(cost.EdgeTime(Edge(length: 1000, speed: 60, signals: 2), 0).Value, 3));

        var slow = new CostModel { VehicleSpeed = Kph.Create(30) };
        Check.Equal(120.0, Math.Round(slow.EdgeTime(edge, 0).Value, 3));

        var heavy = new CostModel { LoadFactor = 0.99 };
        Check.Equal(720.0, Math.Round(heavy.EdgeTime(Edge(length: 1000, speed: 4, signals: 0), 1).Value, 3));
        Check.Equal(0.0, cost.EdgeTime(Edge(length: 0, speed: 60, signals: 0), 0).Value);
    }

    public static void PassabilityHeightAndWeightBoundaries()
    {
        var passability = new Passability(new Scenario(Vehicle(height: 3.0, weight: 10)));
        var heightEdge = EdgeOf(EdgeSpec(maxHeight: 3.3));
        Check.Equal(false, passability.IsBlocked(new EdgeId(0), heightEdge, out var none));
        Check.Equal(BlockKind.None, none.Kind);

        var low = EdgeOf(EdgeSpec(maxHeight: 3.29));
        Check.Equal(true, passability.IsBlocked(new EdgeId(0), low, out var height));
        Check.Equal(BlockKind.HeightLimit, height.Kind);
        Check.Equal(true, height.Text.Contains("ограничение высоты"));

        var weightEdge = EdgeOf(EdgeSpec(maxWeight: 10));
        Check.Equal(false, passability.IsBlocked(new EdgeId(0), weightEdge, out _));
        var light = EdgeOf(EdgeSpec(maxWeight: 9.9));
        Check.Equal(true, passability.IsBlocked(new EdgeId(0), light, out var weight));
        Check.Equal(BlockKind.WeightLimit, weight.Kind);
        Check.Equal(true, weight.Text.Contains("ограничение массы"));

        var blocked = new Scenario(Vehicle());
        blocked.Block(new EdgeId(0));
        Check.Equal(true, new Passability(blocked).IsBlocked(new EdgeId(0), heightEdge, out var destroyed));
        Check.Equal(BlockKind.Destroyed, destroyed.Kind);
    }

    public static void ScenarioLoadAndOverrides()
    {
        var scenario = new Scenario(Vehicle());
        scenario.Load = 0;
        scenario.Load = 1;
        Check.Throws<CoreException>(() => scenario.Load = -0.1);
        Check.Throws<CoreException>(() => scenario.Load = 1.1);
        Check.Throws<CoreException>(() => scenario.Load = double.NaN);

        scenario.Block(new EdgeId(1));
        scenario.Block(new EdgeId(1));
        Check.Equal(1, scenario.Blocked.Count);
        scenario.Unblock(new EdgeId(1));
        Check.Equal(0, scenario.Blocked.Count);

        scenario.SetCapacity(new EdgeId(2), VehiclesPerHour.Create(300));
        Check.Equal(300, scenario.CapacityOverrides[new EdgeId(2)].Value);
        scenario.ClearCapacity(new EdgeId(2));
        Check.Equal(false, scenario.CapacityOverrides.ContainsKey(new EdgeId(2)));
    }

    public static void PathFinderSameNodeAndOneWay()
    {
        var builder = new RoadGraphBuilder();
        builder.AddNode(GeoPoint.Create(55.75, 37.60));
        builder.AddNode(GeoPoint.Create(55.751, 37.60));
        builder.AddEdge(
            new NodeId(0), new NodeId(1), Meters.Create(111), Kph.Create(60), 1, 0,
            VehiclesPerHour.Create(900), null, null, RoadClass.Primary, EdgeFlags.None,
            new[] { GeoPoint.Create(55.75, 37.60), GeoPoint.Create(55.751, 37.60) });
        var graph = builder.Build();
        var scenario = new Scenario(Vehicle());
        var cost = new CostModel();

        var same = PathFinder.Shortest(graph, scenario, cost, new NodeId(0), new NodeId(0));
        Check.Equal(true, same is not null);
        Check.Equal(0, same!.EdgeCount);
        Check.Equal(0.0, same.Time.Value);
        Check.Equal(0.0, same.Distance.Value);

        var forward = PathFinder.Shortest(graph, scenario, cost, new NodeId(0), new NodeId(1));
        Check.Equal(true, forward is not null && forward.EdgeCount == 1);
        Check.Equal(true, PathFinder.Shortest(graph, scenario, cost, new NodeId(1), new NodeId(0)) is null);
    }

    public static void PenaltyAlternativesEdgeCases()
    {
        var builder = new RoadGraphBuilder();
        builder.AddNode(GeoPoint.Create(55.75, 37.60));
        builder.AddNode(GeoPoint.Create(55.751, 37.60));
        builder.AddEdge(
            new NodeId(0), new NodeId(1), Meters.Create(111), Kph.Create(60), 1, 0,
            VehiclesPerHour.Create(900), null, null, RoadClass.Primary, EdgeFlags.None,
            new[] { GeoPoint.Create(55.75, 37.60), GeoPoint.Create(55.751, 37.60) });
        var graph = builder.Build();
        var scenario = new Scenario(Vehicle());
        var cost = new CostModel();

        Check.Equal(1, PathFinder.AlternativesByPenalty(graph, scenario, cost, new NodeId(0), new NodeId(1), 3).Count);
        Check.Equal(0, PathFinder.AlternativesByPenalty(graph, scenario, cost, new NodeId(0), new NodeId(1), 0).Count);
        Check.Equal(0, PathFinder.AlternativesByPenalty(graph, scenario, cost, new NodeId(0), new NodeId(1), 3, penaltyFactor: 1.0).Count);
        Check.Equal(0, PathFinder.AlternativesByPenalty(graph, scenario, cost, new NodeId(1), new NodeId(0), 3).Count);
    }

    public static void ConvoyOverrideAndLoad()
    {
        var (graph, route) = ConvoyGraph();
        var scenario = new Scenario(Vehicle(3.0, 10, vehicles: 10, headway: 2));
        scenario.SetCapacity(new EdgeId(0), VehiclesPerHour.Create(300));

        var timeline = ConvoyEstimator.Estimate(graph, route, scenario, new CostModel());
        Check.Equal(new EdgeId(0), timeline.Bottleneck!.Value.Edge);
        Check.Equal(300, timeline.Bottleneck.Value.Capacity.Value);
        Check.Equal(12.0, Math.Round(timeline.Bottleneck.Value.Spacing.Value, 3));
        Check.Equal(228.0, Math.Round(timeline.Arrival.Value, 3));

        var loaded = new Scenario(Vehicle(3.0, 10, vehicles: 10, headway: 2)) { Load = 1 };
        loaded.SetCapacity(new EdgeId(0), VehiclesPerHour.Create(300));
        var slow = ConvoyEstimator.Estimate(graph, route, loaded, new CostModel());
        Check.Equal(240.0, Math.Round(slow.Travel.Value, 3));
        Check.Equal(348.0, Math.Round(slow.Arrival.Value, 3));
    }

    public static void FlowDemandSourceSinkAndLoad()
    {
        var graph = FlowGraph();
        var scenario = new Scenario(Vehicle());
        var cost = new CostModel();
        var source = new NodeId(0);
        var sink = new NodeId(2);

        Check.Equal(1500, FlowSolver.MaxFlow(graph, scenario, cost, source, sink).Value.Value);

        var demand = FlowSolver.MinCostFlow(graph, scenario, cost, source, sink, 300);
        Check.Equal(300, demand.Value.Value);
        Check.Equal(120.0, Math.Round(demand.AverageTime.Value, 3));
        Check.Equal(true, demand.DemandSatisfied);

        var above = FlowSolver.MinCostFlow(graph, scenario, cost, source, sink, 2000);
        Check.Equal(1500, above.Value.Value);
        Check.Equal(false, above.DemandSatisfied);

        var max = FlowSolver.MinCostMaxFlow(graph, scenario, cost, source, sink);
        Check.Equal(1500, max.Value.Value);
        Check.Equal(1500, max.Paths.Sum(path => path.Flow.Value));
        Check.Equal(228.0, Math.Round(max.AverageTime.Value, 3));

        var same = FlowSolver.MaxFlow(graph, scenario, cost, source, source);
        Check.Equal(0, same.Value.Value);
        Check.Equal(0, same.Paths.Count);

        var loadedScenario = new Scenario(Vehicle()) { Load = 1 };
        var loaded = FlowSolver.MaxFlow(graph, loadedScenario, cost, source, sink);
        Check.Equal(1500, loaded.Value.Value);
        Check.Equal(true, loaded.AverageTime.Value > max.AverageTime.Value);

        scenario.SetCapacity(new EdgeId(0), VehiclesPerHour.Create(300));
        Check.Equal(1200, FlowSolver.MaxFlow(graph, scenario, cost, source, sink).Value.Value);
        scenario.SetCapacity(new EdgeId(1), VehiclesPerHour.Create(0));
        Check.Equal(900, FlowSolver.MaxFlow(graph, scenario, cost, source, sink).Value.Value);
    }

    public static void FlowPerEdgeAndDecomposition()
    {
        var graph = FlowGraph();
        var scenario = new Scenario(Vehicle());
        var cost = new CostModel();
        var demand = FlowSolver.MinCostFlow(graph, scenario, cost, new NodeId(0), new NodeId(2), 300);
        Check.Equal(300, demand.PerEdge[new EdgeId(0)].Value);
        Check.Equal(300, demand.PerEdge[new EdgeId(1)].Value);
        Check.Equal(false, demand.PerEdge.ContainsKey(new EdgeId(2)));
        Check.Equal(300, demand.Paths.Single().Flow.Value);
        Check.Equal(120.0, Math.Round(demand.TotalCost.Value / demand.Value.Value, 3));
    }

    private static Vehicle Vehicle(double height = 3.0, double weight = 10, int vehicles = 1, double headway = 0) =>
        new(Meters.Create(height), Meters.Create(2.5), weight, Kph.Create(60), count: vehicles, headway: Seconds.Create(headway));

    private static Edge Edge(double length, double speed, byte signals) => new(
        new NodeId(0), new NodeId(1), Meters.Create(length), Kph.Create(speed), 1, signals,
        VehiclesPerHour.Create(900), null, null, RoadClass.Primary, EdgeFlags.None, 0, 0);

    private static Edge EdgeOf(Edge edge) => edge with { };

    private static Edge EdgeSpec(double? maxHeight = null, double? maxWeight = null) => new(
        new NodeId(0), new NodeId(1), Meters.Create(1000), Kph.Create(60), 1, 0,
        VehiclesPerHour.Create(900), maxHeight is null ? null : Meters.Create(maxHeight.Value), maxWeight,
        RoadClass.Primary, EdgeFlags.None, 0, 0);

    private static (RoadGraph Graph, Route Route) ConvoyGraph()
    {
        var builder = new RoadGraphBuilder();
        var a = GeoPoint.Create(56.0, 92.0);
        var b = GeoPoint.Create(56.0, 92.01);
        var c = GeoPoint.Create(56.0, 92.02);
        builder.AddNode(a);
        builder.AddNode(b);
        builder.AddNode(c);
        builder.AddEdge(new NodeId(0), new NodeId(1), Meters.Create(1000), Kph.Create(60), 1, 0,
            VehiclesPerHour.Create(900), null, null, RoadClass.Primary, EdgeFlags.None, new[] { a, b });
        builder.AddEdge(new NodeId(1), new NodeId(2), Meters.Create(1000), Kph.Create(60), 1, 0,
            VehiclesPerHour.Create(900), null, null, RoadClass.Primary, EdgeFlags.None, new[] { b, c });
        var graph = builder.Build();
        var route = new Route(new[] { new EdgeId(0), new EdgeId(1) }, Seconds.Create(120), Meters.Create(2000));
        return (graph, route);
    }

    private static RoadGraph FlowGraph()
    {
        var builder = new RoadGraphBuilder();
        var a = GeoPoint.Create(56.0, 92.0);
        var b = GeoPoint.Create(56.0, 92.005);
        var c = GeoPoint.Create(56.0, 92.01);
        builder.AddNode(a);
        builder.AddNode(b);
        builder.AddNode(c);
        builder.AddEdge(new NodeId(0), new NodeId(1), Meters.Create(1000), Kph.Create(60), 1, 0,
            VehiclesPerHour.Create(600), null, null, RoadClass.Primary, EdgeFlags.None, new[] { a, b });
        builder.AddEdge(new NodeId(1), new NodeId(2), Meters.Create(1000), Kph.Create(60), 1, 0,
            VehiclesPerHour.Create(600), null, null, RoadClass.Primary, EdgeFlags.None, new[] { b, c });
        builder.AddEdge(new NodeId(0), new NodeId(2), Meters.Create(5000), Kph.Create(60), 1, 0,
            VehiclesPerHour.Create(900), null, null, RoadClass.Primary, EdgeFlags.None, new[] { a, c });
        return builder.Build();
    }
}
