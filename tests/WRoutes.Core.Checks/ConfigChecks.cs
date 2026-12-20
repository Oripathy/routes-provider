using WRoutes.Core;
using WRoutes.Core.Config;
using WRoutes.Core.Domain;
using WRoutes.Core.Flow;
using WRoutes.Core.Geo;
using WRoutes.Core.Routing;
using WRoutes.Core.Scenarios;
using WRoutes.Core.Units;

namespace WRoutes.Core.Checks;

/// <summary>Проверки WRoutes.config.json: значения по умолчанию, валидация, сохранение, влияние.</summary>
public static class ConfigChecks
{
    public static void DefaultsMatchCurrentModel()
    {
        var config = new SimulationConfig();
        config.Validate();
        var cost = config.ToCostModel(60);
        var defaults = new CostModel();

        Check.Equal(defaults.SignalDelay.Value, cost.SignalDelay.Value);
        Check.Equal(defaults.TurnStraight.Value, cost.TurnStraight.Value);
        Check.Equal(defaults.TurnRight.Value, cost.TurnRight.Value);
        Check.Equal(defaults.TurnLeft.Value, cost.TurnLeft.Value);
        Check.Equal(defaults.TurnUturn.Value, cost.TurnUturn.Value);
        Check.Equal(defaults.LoadFactor, cost.LoadFactor);
        Check.Equal(defaults.MinimumSpeed.Value, cost.MinimumSpeed.Value);
        Check.Equal(defaults.HeightClearance.Value, cost.HeightClearance.Value);
        Check.Equal(3, config.AlternativeRoutes);
        Check.Equal(3.0, config.AlternativePenaltyFactor);
    }

    public static void ValidationRejectsBadValues()
    {
        var bad = new Action<SimulationConfig>[]
        {
            c => c.SignalDelaySeconds = -1,
            c => c.TurnRightSeconds = double.NaN,
            c => c.TurnLeftSeconds = double.PositiveInfinity,
            c => c.TurnUturnSeconds = -0.1,
            c => c.LoadFactor = -0.1,
            c => c.LoadFactor = 1.1,
            c => c.MinimumSpeedKph = 0,
            c => c.MinimumSpeedKph = double.NaN,
            c => c.HeightClearanceMeters = -1,
            c => c.AlternativeRoutes = 0,
            c => c.AlternativeRoutes = 11,
            c => c.AlternativePenaltyFactor = 1.0,
            c => c.AlternativePenaltyFactor = double.NaN,
        };
        foreach (var mutate in bad)
        {
            var config = new SimulationConfig();
            mutate(config);
            var error = Check.Throws<CoreException>(config.Validate);
            Check.Equal(ErrorCode.InvalidScenario, error.Code);
        }
    }

    public static void JsonRoundtripAndMissingFile()
    {
        var path = Path.Combine(CheckTemp.Directory(), $"config-{Guid.NewGuid():N}.json");
        try
        {
            var defaults = ConfigStore.Load(path);
            Check.Equal(15.0, defaults.SignalDelaySeconds);
            Check.Equal(3, defaults.AlternativeRoutes);

            var config = new SimulationConfig
            {
                SignalDelaySeconds = 22.5,
                TurnStraightSeconds = 1.5,
                TurnRightSeconds = 4.5,
                TurnLeftSeconds = 12,
                TurnUturnSeconds = 30,
                LoadFactor = 0.35,
                MinimumSpeedKph = 7,
                HeightClearanceMeters = 0.15,
                AlternativeRoutes = 5,
                AlternativePenaltyFactor = 4.5,
            };
            ConfigStore.Save(config, path);
            var json = File.ReadAllText(path);
            Check.Equal(true, json.Contains("\"signalDelaySeconds\""));
            Check.Equal(true, json.Contains("\"heightClearanceMeters\""));

            var loaded = ConfigStore.Load(path);
            Check.Equal(22.5, loaded.SignalDelaySeconds);
            Check.Equal(1.5, loaded.TurnStraightSeconds);
            Check.Equal(4.5, loaded.TurnRightSeconds);
            Check.Equal(12.0, loaded.TurnLeftSeconds);
            Check.Equal(30.0, loaded.TurnUturnSeconds);
            Check.Equal(0.35, loaded.LoadFactor);
            Check.Equal(7.0, loaded.MinimumSpeedKph);
            Check.Equal(0.15, loaded.HeightClearanceMeters);
            Check.Equal(5, loaded.AlternativeRoutes);
            Check.Equal(4.5, loaded.AlternativePenaltyFactor);
            Check.Equal(false, File.Exists(path + ".tmp"));
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    public static void BrokenJsonAndInvalidFileRejected()
    {
        var directory = CheckTemp.Directory();
        var broken = Path.Combine(directory, $"broken-{Guid.NewGuid():N}.json");
        var invalid = Path.Combine(directory, $"invalid-{Guid.NewGuid():N}.json");
        var emptyObject = Path.Combine(directory, $"empty-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(broken, "{ not json");
            Check.Equal(
                ErrorCode.InvalidScenario,
                Check.Throws<CoreException>(() => ConfigStore.Load(broken)).Code);

            File.WriteAllText(invalid, "{\"signalDelaySeconds\": -5}");
            Check.Equal(
                ErrorCode.InvalidScenario,
                Check.Throws<CoreException>(() => ConfigStore.Load(invalid)).Code);

            // Отсутствующие поля берутся из значений по умолчанию.
            File.WriteAllText(emptyObject, "{}");
            var defaults = ConfigStore.Load(emptyObject);
            Check.Equal(15.0, defaults.SignalDelaySeconds);
            Check.Equal(0.3, defaults.HeightClearanceMeters);

            Check.Equal(
                ErrorCode.InvalidScenario,
                Check.Throws<CoreException>(() => ConfigStore.Save(new SimulationConfig { LoadFactor = 2 }, invalid)).Code);
        }
        finally
        {
            foreach (var file in new[] { broken, invalid, emptyObject })
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }
    }

    public static void ConfigChangesCostPassabilityAndFlow()
    {
        var config = new SimulationConfig
        {
            SignalDelaySeconds = 20,
            TurnRightSeconds = 8,
            LoadFactor = 0.8,
            MinimumSpeedKph = 10,
            HeightClearanceMeters = 0.1,
        };
        config.Validate();
        var cost = config.ToCostModel(60);
        var edge = new Edge(
            new NodeId(0), new NodeId(1), Meters.Create(1000), Kph.Create(60), 1, 1,
            VehiclesPerHour.Create(900), null, null, RoadClass.Primary, EdgeFlags.None, 0, 0);
        Check.Equal(80.0, cost.EdgeTime(edge, 0).Value); // 60 с + 20 с светофора
        Check.Equal(8.0, cost.TurnTime(0, 90).Value);
        var slowEdge = edge with { SpeedLimit = Kph.Create(6), Signals = 0 };
        Check.Equal(360.0, cost.EdgeTime(slowEdge, 1).Value); // минимум 10 км/ч → 1000/10*3.6

        var builder = new RoadGraphBuilder();
        var a = GeoPoint.Create(56.0, 92.0);
        var b = GeoPoint.Create(56.0, 92.02);
        var c = GeoPoint.Create(56.01, 92.01);
        builder.AddNode(a);
        builder.AddNode(b);
        builder.AddNode(c);
        builder.AddEdge(
            new NodeId(0), new NodeId(1), Meters.Create(1000), Kph.Create(60), 1, 0,
            VehiclesPerHour.Create(900), Meters.Create(3.2), null, RoadClass.Primary, EdgeFlags.None,
            new[] { a, b });
        builder.AddEdge(
            new NodeId(0), new NodeId(2), Meters.Create(1000), Kph.Create(60), 1, 0,
            VehiclesPerHour.Create(900), null, null, RoadClass.Primary, EdgeFlags.None,
            new[] { a, c });
        builder.AddEdge(
            new NodeId(2), new NodeId(1), Meters.Create(1000), Kph.Create(60), 1, 0,
            VehiclesPerHour.Create(900), null, null, RoadClass.Primary, EdgeFlags.None,
            new[] { c, b });
        var graph = builder.Build();
        var scenario = new Scenario(new Vehicle(Meters.Create(3.0), Meters.Create(2.5), 10, Kph.Create(60)));

        // По умолчанию запас 0.3 м: мост 3.2 м при машине 3.0 м запрещён, едем в объезд.
        var strict = new CostModel();
        var detour = PathFinder.Shortest(graph, scenario, strict, new NodeId(0), new NodeId(1));
        Check.Equal(true, detour is not null && detour.EdgeCount == 2);
        Check.Equal(900, FlowSolver.MaxFlow(graph, scenario, strict, new NodeId(0), new NodeId(1)).Value.Value);

        // В конфиге запас 0.1 м: мост разрешён, маршрут короче и поток больше.
        var allowed = PathFinder.Shortest(graph, scenario, cost, new NodeId(0), new NodeId(1));
        Check.Equal(true, allowed is not null && allowed.EdgeCount == 1);
        Check.Equal(1800, FlowSolver.MaxFlow(graph, scenario, cost, new NodeId(0), new NodeId(1)).Value.Value);
    }
}
