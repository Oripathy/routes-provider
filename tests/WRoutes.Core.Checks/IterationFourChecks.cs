using WRoutes.Core.Convoy;
using WRoutes.Core.Domain;
using WRoutes.Core.Routing;
using WRoutes.Core.Scenarios;
using WRoutes.Core.Units;

namespace WRoutes.Core.Checks;

/// <summary>Проверки модели колонны: время прибытия, ожидание, узкое место.</summary>
public static class ConvoyChecks
{
    public static void SingleVehicleHasNoSpread()
    {
        var (graph, route) = Build();
        var timeline = ConvoyEstimator.Estimate(graph, route, Scenario(vehicles: 1), new CostModel());

        Check.Equal(120.0, Math.Round(timeline.Arrival.Value, 3));
        Check.Equal(120.0, Math.Round(timeline.Travel.Value, 3));
        Check.Equal(0.0, Math.Round(timeline.Waiting.Value, 3));
        Check.Equal(false, timeline.Bottleneck is not null);
        Check.Equal(2, timeline.Legs.Count);
    }

    public static void BottleneckSetsSpacingForWholeColumn()
    {
        var (graph, route) = Build(capacity0: 900, capacity1: 300);
        var scenario = Scenario(vehicles: 10, headwaySeconds: 2);

        var timeline = ConvoyEstimator.Estimate(graph, route, scenario, new CostModel());

        // Узкое место 300 авт/ч → 12 с между машинами. 120 с в пути + 9 × 12 с.
        Check.Equal(228.0, Math.Round(timeline.Arrival.Value, 3));
        Check.Equal(120.0, Math.Round(timeline.Travel.Value, 3));
        Check.Equal(90.0, Math.Round(timeline.Waiting.Value, 3));
        Check.Equal(true, timeline.Bottleneck is not null);
        Check.Equal(new EdgeId(1), timeline.Bottleneck!.Value.Edge);
        Check.Equal(300, timeline.Bottleneck.Value.Capacity.Value);
        Check.Equal(12.0, Math.Round(timeline.Bottleneck.Value.Spacing.Value, 3));
    }

    public static void OwnHeadwayCanDominate()
    {
        var (graph, route) = Build(capacity0: 1800, capacity1: 1800);
        var scenario = Scenario(vehicles: 10, headwaySeconds: 5);

        var timeline = ConvoyEstimator.Estimate(graph, route, scenario, new CostModel());

        Check.Equal(165.0, Math.Round(timeline.Arrival.Value, 3));
        Check.Equal(0.0, Math.Round(timeline.Waiting.Value, 3));
        Check.Equal(5.0, Math.Round(timeline.Bottleneck!.Value.Spacing.Value, 3));
    }

    public static void ZeroCapacityIsCapped()
    {
        var (graph, route) = Build(capacity0: 0, capacity1: 900);
        var scenario = Scenario(vehicles: 2, headwaySeconds: 2);

        var timeline = ConvoyEstimator.Estimate(graph, route, scenario, new CostModel());

        // Ёмкость 0 считается как 1 авт/ч: 3600 с между машинами, не деление на ноль.
        Check.Equal(120.0 + 3600.0, Math.Round(timeline.Arrival.Value, 3));
        Check.Equal(3600.0, Math.Round(timeline.Bottleneck!.Value.Spacing.Value, 3));
    }

    private static Scenario Scenario(int vehicles, double headwaySeconds = 0) =>
        new(new Vehicle(
            Meters.Create(3.0),
            Meters.Create(2.5),
            10,
            Kph.Create(60),
            count: vehicles,
            headway: Seconds.Create(headwaySeconds)));

    private static (RoadGraph Graph, Route Route) Build(int capacity0 = 900, int capacity1 = 900)
    {
        var builder = new RoadGraphBuilder();
        var a = builder.AddNode(GeoPoint.Create(56.0, 92.0));
        var b = builder.AddNode(GeoPoint.Create(56.0, 92.01));
        var c = builder.AddNode(GeoPoint.Create(56.0, 92.02));

        Add(builder, a, b, capacity0);
        Add(builder, b, c, capacity1);

        var graph = builder.Build();
        var cost = new CostModel();
        var first = graph.Edge(new EdgeId(0));
        var second = graph.Edge(new EdgeId(1));
        var time = cost.EdgeTime(first, 0).Value + cost.EdgeTime(second, 0).Value;
        var distance = first.Length.Value + second.Length.Value;

        return (graph, new Route(new[] { new EdgeId(0), new EdgeId(1) }, Seconds.Create(time), Meters.Create(distance)));
    }

    private static void Add(RoadGraphBuilder builder, NodeId from, NodeId to, int capacity)
    {
        builder.AddEdge(
            from,
            to,
            Meters.Create(1000),
            Kph.Create(60),
            lanes: 1,
            signals: 0,
            VehiclesPerHour.Create(capacity),
            maxHeight: null,
            maxWeight: null,
            RoadClass.Primary,
            EdgeFlags.None,
            new[] { GeoPoint.Create(56.0, 92.0 + (from.Value * 0.01)), GeoPoint.Create(56.0, 92.0 + (to.Value * 0.01)) });
    }
}
