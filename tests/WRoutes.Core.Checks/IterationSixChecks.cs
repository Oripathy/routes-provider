using System.Text.Json;
using WRoutes.Core.Domain;
using WRoutes.Core.Flow;
using WRoutes.Core.Routing;
using WRoutes.Core.Scenarios;
using WRoutes.Core.Units;
using WRoutes.Data.Export;
using WRoutes.Data.Storage;

namespace WRoutes.Core.Checks;

/// <summary>Проверки сценариев и экспорта.</summary>
public static class ScenarioChecks
{
    public static void RoundTripsScenario()
    {
        var directory = CheckTemp.Directory();
        var path = Path.Combine(directory, $"scenario-{Guid.NewGuid():N}.json");

        try
        {
            var state = new ScenarioState(
                new Vehicle(Meters.Create(3.4), Meters.Create(2.5), 20, Kph.Create(80), count: 12, headway: Seconds.Create(3)),
                0.4,
                new[] { new EdgeId(1), new EdgeId(2) },
                new Dictionary<EdgeId, int> { [new EdgeId(5)] = 300 },
                new NodeId(3),
                new NodeId(7),
                "siberian.graph.bin");

            ScenarioStore.Save(state, path);
            var loaded = ScenarioStore.Load(path);

            Check.Equal(3.4, loaded.Vehicle.Height.Value);
            Check.Equal(20.0, loaded.Vehicle.WeightTonnes);
            Check.Equal(12, loaded.Vehicle.Count);
            Check.Equal(3.0, loaded.Vehicle.Headway.Value);
            Check.Equal(0.4, loaded.Load);
            Check.Equal(2, loaded.Blocked.Count);
            Check.Equal(300, loaded.Capacity[new EdgeId(5)]);
            Check.Equal(new NodeId(3), loaded.From);
            Check.Equal(new NodeId(7), loaded.To);
            Check.Equal("siberian.graph.bin", loaded.GraphFile);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    public static void RejectsForeignVersion()
    {
        var directory = CheckTemp.Directory();
        var path = Path.Combine(directory, $"scenario-bad-{Guid.NewGuid():N}.json");

        try
        {
            File.WriteAllText(path, "{\"version\": 99}");
            var error = Check.Throws<CoreException>(() => ScenarioStore.Load(path));
            Check.Equal(ErrorCode.InvalidScenario, error.Code);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    public static void GeoJsonHasLineAndProperties()
    {
        var (graph, route) = Build();
        var vehicle = new Vehicle(Meters.Create(3.0), Meters.Create(2.5), 10, Kph.Create(60));
        var json = Exporter.RouteToGeoJson(graph, route, vehicle, 0.2);

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Check.Equal("FeatureCollection", root.GetProperty("type").GetString());

        var feature = root.GetProperty("features")[0];
        Check.Equal("LineString", feature.GetProperty("geometry").GetProperty("type").GetString());
        Check.Equal(3, feature.GetProperty("geometry").GetProperty("coordinates").GetArrayLength());
        Check.Equal(2.0, Math.Round(feature.GetProperty("properties").GetProperty("distanceKm").GetDouble(), 3));
        Check.Equal(2, feature.GetProperty("properties").GetProperty("segments").GetInt32());
    }

    public static void CsvHasHeaderAndRows()
    {
        var (graph, route) = Build();
        var csv = Exporter.RoutesToCsv(graph, new[] { route, route });

        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Check.Equal(3, lines.Length);
        Check.Equal(true, lines[0].StartsWith("route,distance_km", StringComparison.Ordinal));
        Check.Equal(true, lines[1].StartsWith("1,2,2,2", StringComparison.Ordinal));
    }

    public static void FlowCsvListsEdges()
    {
        var (graph, route) = Build();
        var scenario = new Scenario(new Vehicle(Meters.Create(3), Meters.Create(2.5), 10, Kph.Create(60)));
        var solution = FlowSolver.MaxFlow(graph, scenario, new CostModel(), new NodeId(0), new NodeId(2));
        var csv = Exporter.FlowToCsv(graph, solution);

        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Check.Equal(1 + solution.PerEdge.Count, lines.Length);
        Check.Equal(true, lines[0].StartsWith("edge,from_node,to_node", StringComparison.Ordinal));
        Check.Equal(2, solution.PerEdge.Count);
        Check.Equal(900, solution.Value.Value);
    }

    private static (RoadGraph Graph, Route Route) Build()
    {
        var builder = new RoadGraphBuilder();
        var a = builder.AddNode(GeoPoint.Create(56.0, 92.0));
        var b = builder.AddNode(GeoPoint.Create(56.0, 92.01));
        var c = builder.AddNode(GeoPoint.Create(56.0, 92.02));

        Add(builder, a, b);
        Add(builder, b, c);
        var graph = builder.Build();

        var cost = new CostModel();
        var first = graph.Edge(new EdgeId(0));
        var second = graph.Edge(new EdgeId(1));
        var time = cost.EdgeTime(first, 0).Value + cost.EdgeTime(second, 0).Value;
        var distance = first.Length.Value + second.Length.Value;

        return (graph, new Route(new[] { new EdgeId(0), new EdgeId(1) }, Seconds.Create(time), Meters.Create(distance)));
    }

    private static void Add(RoadGraphBuilder builder, NodeId from, NodeId to)
    {
        builder.AddEdge(
            from,
            to,
            Meters.Create(1000),
            Kph.Create(60),
            lanes: 1,
            signals: 0,
            VehiclesPerHour.Create(900),
            maxHeight: null,
            maxWeight: null,
            RoadClass.Primary,
            EdgeFlags.None,
            new[] { GeoPoint.Create(56.0, 92.0 + (from.Value * 0.01)), GeoPoint.Create(56.0, 92.0 + (to.Value * 0.01)) });
    }
}
