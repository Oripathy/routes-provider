using WRoutes.Core.Domain;
using WRoutes.Core.Flow;
using WRoutes.Core.Routing;
using WRoutes.Core.Scenarios;
using WRoutes.Core.Units;

namespace WRoutes.Core.Checks;

/// <summary>Проверки пропускной способности: Dinic, поток минимальной стоимости, разложение.</summary>
public static class FlowChecks
{
    public static void DinicUsesBothRoutes()
    {
        var (graph, scenario, cost) = Build();
        var solution = FlowSolver.MaxFlow(graph, scenario, cost, Source, Sink);

        Check.Equal(1500, solution.Value.Value);
        Check.Equal(4, solution.PerEdge.Count);
        Check.Equal(500, solution.PerEdge[new EdgeId(0)].Value);
        Check.Equal(1000, solution.PerEdge[new EdgeId(2)].Value);
    }

    public static void MinCostFlowPicksShortRoute()
    {
        var (graph, scenario, cost) = Build();
        var solution = FlowSolver.MinCostFlow(graph, scenario, cost, Source, Sink, demand: 300);

        Check.Equal(300, solution.Value.Value);
        Check.Equal(true, solution.DemandSatisfied);
        Check.Equal(2, solution.PerEdge.Count);
        Check.Equal(false, solution.PerEdge.ContainsKey(new EdgeId(2)));
        Check.Equal(12.0, Math.Round(solution.AverageTime.Value, 3));
    }

    public static void MinCostMaxFlowKeepsValueAndCutsCost()
    {
        var (graph, scenario, cost) = Build();
        var shortest = FlowSolver.MinCostMaxFlow(graph, scenario, cost, Source, Sink);

        Check.Equal(1500, shortest.Value.Value);
        // 500 машин по короткому пути (12 с) и 1000 по длинному (1200 с).
        Check.Equal(804.0, Math.Round(shortest.AverageTime.Value, 3));
    }

    public static void DecompositionMatchesValue()
    {
        var (graph, scenario, cost) = Build();
        var solution = FlowSolver.MinCostMaxFlow(graph, scenario, cost, Source, Sink);

        var sum = solution.Paths.Sum(path => path.Flow.Value);
        Check.Equal(solution.Value.Value, sum);
        Check.Equal(true, solution.Paths.Count >= 2);
        Check.Equal(true, solution.Paths.All(path => path.Flow.Value > 0));
    }

    public static void BlockedRouteLowersThroughput()
    {
        var (graph, scenario, cost) = Build();
        scenario.Block(new EdgeId(0));
        scenario.Block(new EdgeId(1));

        var solution = FlowSolver.MaxFlow(graph, scenario, cost, Source, Sink);

        Check.Equal(1000, solution.Value.Value);
        Check.Equal(false, solution.PerEdge.ContainsKey(new EdgeId(0)));
    }

    public static void NoPathGivesZero()
    {
        var (graph, scenario, cost) = Build();
        scenario.Block(new EdgeId(0));
        scenario.Block(new EdgeId(1));
        scenario.Block(new EdgeId(2));
        scenario.Block(new EdgeId(3));

        var solution = FlowSolver.MaxFlow(graph, scenario, cost, Source, Sink);

        Check.Equal(0, solution.Value.Value);
        Check.Equal(0, solution.Paths.Count);
    }

    public static void DemandAboveCapacityIsReported()
    {
        var (graph, scenario, cost) = Build();
        var solution = FlowSolver.MinCostFlow(graph, scenario, cost, Source, Sink, demand: 5000);

        Check.Equal(1500, solution.Value.Value);
        Check.Equal(false, solution.DemandSatisfied);
    }

    private static NodeId Source => new(0);

    private static NodeId Sink => new(3);

    private static (RoadGraph Graph, Scenario Scenario, CostModel Cost) Build()
    {
        var builder = new RoadGraphBuilder();
        var source = builder.AddNode(GeoPoint.Create(56.0, 92.0));
        var a = builder.AddNode(GeoPoint.Create(56.0, 92.001));
        var b = builder.AddNode(GeoPoint.Create(56.01, 92.0));
        var sink = builder.AddNode(GeoPoint.Create(56.01, 92.01));

        // Короткий путь: 100 м, 60 км/ч → 6 с на участок.
        Add(builder, source, a, meters: 100, capacity: 500);
        Add(builder, a, sink, meters: 100, capacity: 500);

        // Длинный объезд: 10 км, 60 км/ч → 600 с на участок.
        Add(builder, source, b, meters: 10_000, capacity: 1000);
        Add(builder, b, sink, meters: 10_000, capacity: 1000);

        var scenario = new Scenario(new Vehicle(Meters.Create(3), Meters.Create(2.5), 10, Kph.Create(60)));
        return (builder.Build(), scenario, new CostModel());
    }

    private static void Add(RoadGraphBuilder builder, NodeId from, NodeId to, double meters, int capacity)
    {
        builder.AddEdge(
            from,
            to,
            Meters.Create(meters),
            Kph.Create(60),
            lanes: 1,
            signals: 0,
            VehiclesPerHour.Create(capacity),
            maxHeight: null,
            maxWeight: null,
            RoadClass.Primary,
            EdgeFlags.None,
            new[] { GeoPoint.Create(56.0, 92.0), GeoPoint.Create(56.01, 92.01) });
    }
}
