using System.Text.Json;
using WRoutes.Core;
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

/// <summary>Расширенное покрытие Data: теги, OSM-граф, хранилища, сценарии, экспорт.</summary>
public static class DataCoverageChecks
{
    public static void TagMappingRoadClassesAndRejections()
    {
        var classes = new Dictionary<string, RoadClass>
        {
            ["motorway"] = RoadClass.Motorway,
            ["motorway_link"] = RoadClass.Motorway,
            ["trunk"] = RoadClass.Trunk,
            ["primary"] = RoadClass.Primary,
            ["primary_link"] = RoadClass.Primary,
            ["secondary"] = RoadClass.Secondary,
            ["tertiary"] = RoadClass.Tertiary,
            ["residential"] = RoadClass.Residential,
            ["living_street"] = RoadClass.Residential,
            ["unclassified"] = RoadClass.Residential,
            ["road"] = RoadClass.Residential,
            ["service"] = RoadClass.Service,
            ["track"] = RoadClass.Track,
        };
        foreach (var (highway, expected) in classes)
        {
            Check.Equal(true, TagMapping.TryRoadClass(Tags(("highway", highway)), out var actual));
            Check.Equal(expected, actual);
        }

        Check.Equal(false, TagMapping.TryRoadClass(Tags(("highway", "footway")), out _));
        Check.Equal(false, TagMapping.TryRoadClass(Tags(("highway", "cycleway")), out _));
        Check.Equal(false, TagMapping.TryRoadClass(Tags(), out _));
    }

    public static void TagMappingNumbersAndSpeeds()
    {
        Check.Equal(3.5, TagMapping.ParseMaxWeight("3.5"));
        Check.Equal(3.5, TagMapping.ParseMaxWeight("3,5 т"));
        Check.Equal<double?>(null, TagMapping.ParseMaxWeight("default"));
        Check.Equal<double?>(null, TagMapping.ParseMaxWeight("abc"));
        Check.Equal<double?>(null, TagMapping.ParseMaxWeight("0"));
        Check.Equal<double?>(null, TagMapping.ParseMaxWeight(null));

        Check.Equal(2.0, TagMapping.ParseLanes("2.4", 1));
        Check.Equal((byte)1, TagMapping.ParseLanes("0", 1));
        Check.Equal((byte)12, TagMapping.ParseLanes("50", 1));
        Check.Equal((byte)3, TagMapping.ParseLanes("abc", 3));

        Check.Equal(4.2, TagMapping.ParseMaxHeight("4.2 m")!.Value.Value);
        Check.Equal<Meters?>(null, TagMapping.ParseMaxHeight("0"));

        Check.Equal(5.0, TagMapping.ResolveSpeed("walk", RoadClass.Primary).Value);
        Check.Equal(130.0, TagMapping.ResolveSpeed("none", RoadClass.Primary).Value);
        Check.Equal(60.0, TagMapping.ResolveSpeed("ru:urban", RoadClass.Primary).Value);
        Check.Equal(90.0, TagMapping.ResolveSpeed("ru:rural", RoadClass.Primary).Value);
        Check.Equal(110.0, TagMapping.ResolveSpeed("ru:motorway", RoadClass.Primary).Value);
        Check.Equal(80.0, TagMapping.ResolveSpeed("80 km/h", RoadClass.Primary).Value);
        Check.Equal(80.0, TagMapping.ResolveSpeed("80", RoadClass.Primary).Value);
        Check.Equal(90.0, TagMapping.ResolveSpeed("bad", RoadClass.Primary).Value);
        Check.Equal(90.0, TagMapping.ResolveSpeed(null, RoadClass.Primary).Value);
    }

    public static void TagMappingOnewayFlagsAndSignals()
    {
        Check.Equal(OnewayMode.Forward, TagMapping.ParseOneway(Tags(("junction", "roundabout"))));
        Check.Equal(OnewayMode.Forward, TagMapping.ParseOneway(Tags(("oneway", "yes"))));
        Check.Equal(OnewayMode.Forward, TagMapping.ParseOneway(Tags(("oneway", "1"))));
        Check.Equal(OnewayMode.Backward, TagMapping.ParseOneway(Tags(("oneway", "-1"))));
        Check.Equal(OnewayMode.Backward, TagMapping.ParseOneway(Tags(("oneway", "reverse"))));
        Check.Equal(OnewayMode.Bidirectional, TagMapping.ParseOneway(Tags(("oneway", "no"))));
        Check.Equal(OnewayMode.Bidirectional, TagMapping.ParseOneway(Tags()));

        var flags = TagMapping.ParseFlags(Tags(("tunnel", "yes"), ("bridge", "true"), ("surface", "gravel"), ("junction", "roundabout")));
        Check.Equal(true, flags.HasFlag(EdgeFlags.Tunnel));
        Check.Equal(true, flags.HasFlag(EdgeFlags.Bridge));
        Check.Equal(true, flags.HasFlag(EdgeFlags.Unpaved));
        Check.Equal(true, flags.HasFlag(EdgeFlags.Roundabout));
        var plain = TagMapping.ParseFlags(Tags(("surface", "asphalt"), ("bridge", "viaduct")));
        Check.Equal(EdgeFlags.None, plain);

        Check.Equal(true, TagMapping.IsTrafficSignal(Tags(("highway", "traffic_signals"))));
        Check.Equal(false, TagMapping.IsTrafficSignal(Tags(("highway", "stop"))));
    }

    public static void TagMappingParsesWholeRoadWay()
    {
        var attributes = TagMapping.ParseRoadWay(Tags(
            ("highway", "primary"),
            ("lanes", "3"),
            ("maxspeed", "50"),
            ("maxheight", "4.5"),
            ("maxweight", "20"),
            ("oneway", "yes"),
            ("surface", "gravel"),
            ("bridge", "yes")));

        Check.Equal(true, attributes is not null);
        var value = attributes!.Value;
        Check.Equal(RoadClass.Primary, value.Class);
        Check.Equal((byte)3, value.Lanes);
        Check.Equal(50.0, value.Speed.Value);
        Check.Equal(4.5, value.MaxHeight!.Value.Value);
        Check.Equal(20.0, value.MaxWeight);
        Check.Equal(OnewayMode.Forward, value.Oneway);
        Check.Equal(EdgeFlags.Bridge | EdgeFlags.Unpaved, value.Flags);
        Check.Equal<WayAttributes?>(null, TagMapping.ParseRoadWay(Tags(("highway", "footway"))));
    }

    public static void RoadDefaultsTables()
    {
        Check.Equal(110.0, RoadDefaults.Speed(RoadClass.Motorway).Value);
        Check.Equal(100.0, RoadDefaults.Speed(RoadClass.Trunk).Value);
        Check.Equal(90.0, RoadDefaults.Speed(RoadClass.Primary).Value);
        Check.Equal(80.0, RoadDefaults.Speed(RoadClass.Secondary).Value);
        Check.Equal(70.0, RoadDefaults.Speed(RoadClass.Tertiary).Value);
        Check.Equal(60.0, RoadDefaults.Speed(RoadClass.Residential).Value);
        Check.Equal(40.0, RoadDefaults.Speed(RoadClass.Service).Value);
        Check.Equal(30.0, RoadDefaults.Speed(RoadClass.Track).Value);
        Check.Equal(40.0, RoadDefaults.Speed(RoadClass.Other).Value);
        Check.Equal((byte)2, RoadDefaults.Lanes(RoadClass.Motorway));
        Check.Equal((byte)2, RoadDefaults.Lanes(RoadClass.Trunk));
        Check.Equal((byte)1, RoadDefaults.Lanes(RoadClass.Primary));
        Check.Equal(1900, RoadDefaults.LaneCapacity(RoadClass.Motorway));
        Check.Equal(1600, RoadDefaults.LaneCapacity(RoadClass.Primary));
        Check.Equal(900, RoadDefaults.LaneCapacity(RoadClass.Residential));
        Check.Equal(200, RoadDefaults.LaneCapacity(RoadClass.Track));
        Check.Equal(3800, RoadDefaults.Capacity(RoadClass.Motorway, 2).Value);
        Check.Equal(4200, RoadDefaults.Capacity(RoadClass.Secondary, 3).Value);
    }

    public static void GraphBuilderOneWayAndAttributes()
    {
        var forward = ExtractWithOneWay(OnewayMode.Forward);
        var (graph, stats) = GraphBuilder.Build(forward);
        Check.Equal(1, graph.EdgeCount);
        Check.Equal(1, stats.WaysUsed);
        Check.Equal(2, graph.NodeCount);
        var edge = graph.Edge(new EdgeId(0));
        Check.Equal(true, GeoMath.DistanceMeters(graph.Position(edge.From), GeoPoint.Create(56.0, 92.0)) < 1);
        Check.Equal(true, GeoMath.DistanceMeters(graph.Position(edge.To), GeoPoint.Create(56.002, 92.001)) < 1);
        Check.Equal(RoadClass.Primary, edge.Class);
        Check.Equal(50.0, edge.SpeedLimit.Value);
        Check.Equal((byte)2, edge.Lanes);
        Check.Equal(4.5, edge.MaxHeight!.Value.Value);
        Check.Equal(20.0, edge.MaxWeight);
        Check.Equal(3200, edge.Capacity.Value);
        Check.Equal(EdgeFlags.Tunnel | EdgeFlags.Unpaved, edge.Flags);

        var backward = ExtractWithOneWay(OnewayMode.Backward);
        var (backGraph, _) = GraphBuilder.Build(backward);
        Check.Equal(1, backGraph.EdgeCount);
        var backEdge = backGraph.Edge(new EdgeId(0));
        Check.Equal(true, GeoMath.DistanceMeters(backGraph.Position(backEdge.From), GeoPoint.Create(56.002, 92.001)) < 1);
        Check.Equal(true, GeoMath.DistanceMeters(backGraph.Position(backEdge.To), GeoPoint.Create(56.0, 92.0)) < 1);

        var roundabout = ExtractWithOneWay(OnewayMode.Forward, EdgeFlags.Roundabout);
        var (roundGraph, _) = GraphBuilder.Build(roundabout);
        Check.Equal(1, roundGraph.EdgeCount);
        Check.Equal(true, roundGraph.Edge(new EdgeId(0)).Flags.HasFlag(EdgeFlags.Roundabout));
    }

    public static void GraphBuilderSignalsAtWayEnds()
    {
        var extract = new OsmExtract();
        extract.Nodes[1] = GeoPoint.Create(56.0, 92.0);
        extract.Nodes[2] = GeoPoint.Create(56.001, 92.001);
        extract.Nodes[3] = GeoPoint.Create(56.002, 92.0);
        extract.Signals.Add(1);
        extract.Signals.Add(3);
        extract.Ways.Add(new RoadWay(
            10,
            new long[] { 1, 2, 3 },
            new WayAttributes(RoadClass.Residential, 1, Kph.Create(60), null, null, EdgeFlags.None, OnewayMode.Bidirectional)));

        var (graph, _) = GraphBuilder.Build(extract);
        Check.Equal(2, graph.EdgeCount);
        Check.Equal((byte)1, graph.Edge(new EdgeId(0)).Signals);
        Check.Equal((byte)1, graph.Edge(new EdgeId(1)).Signals);
    }

    public static void GraphStoreRejectsBadFilesAndBounds()
    {
        Check.Equal(
            ErrorCode.InvalidScenario,
            Check.Throws<CoreException>(() => GraphBounds.FromCorners(91, 0, 0, 0)).Code);
        Check.Equal(
            ErrorCode.InvalidScenario,
            Check.Throws<CoreException>(() => GraphBounds.FromCorners(0, 0, double.NaN, 0)).Code);

        var directory = CheckTemp.Directory();
        var path = Path.Combine(directory, $"bad-{Guid.NewGuid():N}.bin");
        try
        {
            File.WriteAllBytes(path, new byte[] { (byte)'X', (byte)'X', (byte)'X', (byte)'X', 5, 0, 0, 0 });
            Check.Equal(
                ErrorCode.InvalidScenario,
                Check.Throws<CoreException>(() => GraphStore.Load(path)).Code);

            File.WriteAllBytes(path, new byte[] { (byte)'W', (byte)'R', (byte)'G', (byte)'1', 4, 0, 0, 0 });
            Check.Equal(
                ErrorCode.InvalidScenario,
                Check.Throws<CoreException>(() => GraphStore.Load(path)).Code);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    public static void GraphStoreRoundTripsEveryField()
    {
        var path = Path.Combine(CheckTemp.Directory(), $"fields-{Guid.NewGuid():N}.bin");
        try
        {
            var builder = new RoadGraphBuilder();
            builder.AddNode(GeoPoint.Create(56.0, 92.0), 1);
            builder.AddNode(GeoPoint.Create(56.002, 92.002));
            builder.AddEdge(
                new NodeId(0),
                new NodeId(1),
                Meters.Create(300),
                Kph.Create(77),
                3,
                2,
                VehiclesPerHour.Create(1234),
                Meters.Create(4.5),
                12.5,
                RoadClass.Secondary,
                EdgeFlags.Tunnel | EdgeFlags.Unpaved,
                new[] { GeoPoint.Create(56.0, 92.0), GeoPoint.Create(56.001, 92.003), GeoPoint.Create(56.002, 92.002) });
            GraphStore.Save(builder.Build(), path);
            var loaded = GraphStore.Load(path);

            Check.Equal(2, loaded.NodeCount);
            Check.Equal(1, loaded.EdgeCount);
            Check.Equal((byte)1, loaded.Node(new NodeId(0)).Signals);
            var edge = loaded.Edge(new EdgeId(0));
            Check.Equal(77.0, edge.SpeedLimit.Value);
            Check.Equal((byte)3, edge.Lanes);
            Check.Equal((byte)2, edge.Signals);
            Check.Equal(1234, edge.Capacity.Value);
            Check.Equal(4.5, edge.MaxHeight!.Value.Value);
            Check.Equal(12.5, edge.MaxWeight);
            Check.Equal(RoadClass.Secondary, edge.Class);
            Check.Equal(EdgeFlags.Tunnel | EdgeFlags.Unpaved, edge.Flags);
            Check.Equal(3, edge.GeometryPointCount);
            Check.Equal(true, Math.Abs(edge.Length.Value - 300) < 0.01);
            var middle = loaded.Geometry(edge)[1];
            Check.Equal(true, Math.Abs(middle.Lat - 56.001) < 1e-6);
            Check.Equal(true, Math.Abs(middle.Lon - 92.003) < 1e-6);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    public static void GraphStoreEmptyAndPartialSlice()
    {
        var emptyPath = Path.Combine(CheckTemp.Directory(), $"empty-{Guid.NewGuid():N}.bin");
        var slicePath = Path.Combine(CheckTemp.Directory(), $"slice-{Guid.NewGuid():N}.bin");
        try
        {
            GraphStore.Save(new RoadGraphBuilder().Build(), emptyPath);
            var empty = GraphStore.Load(emptyPath);
            Check.Equal(0, empty.NodeCount);
            Check.Equal(0, empty.EdgeCount);

            var builder = new RoadGraphBuilder();
            builder.AddNode(GeoPoint.Create(56.0, 92.0));
            builder.AddNode(GeoPoint.Create(56.01, 92.01));
            builder.AddEdge(
                new NodeId(0), new NodeId(1), Meters.Create(1500), Kph.Create(60), 1, 0,
                VehiclesPerHour.Create(900), null, null, RoadClass.Primary, EdgeFlags.None,
                new[] { GeoPoint.Create(56.0, 92.0), GeoPoint.Create(56.01, 92.01) });
            GraphStore.Save(builder.Build(), slicePath);

            // В область попал один узел, но ни одного ребра — это ошибка области.
            Check.Equal(
                ErrorCode.InvalidScenario,
                Check.Throws<CoreException>(() =>
                    GraphStore.Load(slicePath, new GraphBounds(55.999, 91.999, 56.001, 92.001))).Code);
        }
        finally
        {
            foreach (var file in new[] { emptyPath, slicePath })
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }
    }

    public static void ScenarioStoreRejectsBrokenFilesAndClamps()
    {
        var directory = CheckTemp.Directory();
        var missingVehicle = Path.Combine(directory, $"nov-{Guid.NewGuid():N}.json");
        var broken = Path.Combine(directory, $"broken-{Guid.NewGuid():N}.json");
        var clamped = Path.Combine(directory, $"clamped-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(missingVehicle, "{\"version\":1,\"load\":0.5}");
            Check.Equal(
                ErrorCode.InvalidScenario,
                Check.Throws<CoreException>(() => ScenarioStore.Load(missingVehicle)).Code);

            File.WriteAllText(broken, "{ this is not json");
            Check.Equal(
                ErrorCode.InvalidScenario,
                Check.Throws<CoreException>(() => ScenarioStore.Load(broken)).Code);

            File.WriteAllText(clamped, """
                {
                  "version": 1,
                  "load": 5,
                  "blocked": [],
                  "capacity": {},
                  "vehicle": {
                    "heightM": 3,
                    "widthM": 2.5,
                    "weightTonnes": 10,
                    "maxSpeedKph": 60,
                    "count": 0,
                    "headwaySeconds": -3
                  }
                }
                """);
            var state = ScenarioStore.Load(clamped);
            Check.Equal(1.0, state.Load);
            Check.Equal(1, state.Vehicle.Count);
            Check.Equal(0.0, state.Vehicle.Headway.Value);
            Check.Equal(2.5, state.Vehicle.Width.Value);
        }
        finally
        {
            foreach (var file in new[] { missingVehicle, broken, clamped })
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }
    }

    public static void ScenarioStateToScenarioAppliesAll()
    {
        var vehicle = new Vehicle(Meters.Create(3), Meters.Create(2.5), 10, Kph.Create(60));
        var state = new ScenarioState(
            vehicle,
            0.25,
            new[] { new EdgeId(4) },
            new Dictionary<EdgeId, int> { [new EdgeId(5)] = 300 },
            new NodeId(1),
            new NodeId(2),
            "graph.bin");
        var scenario = state.ToScenario();
        Check.Equal(0.25, scenario.Load);
        Check.Equal(true, scenario.Blocked.Contains(new EdgeId(4)));
        Check.Equal(300, scenario.CapacityOverrides[new EdgeId(5)].Value);
        Check.Equal(true, state.Validate(10, 10) is null);
    }

    public static void ScenarioStoreRoundTripsSliceBounds()
    {
        var path = Path.Combine(CheckTemp.Directory(), $"scenario-bounds-{Guid.NewGuid():N}.json");
        var legacy = Path.Combine(CheckTemp.Directory(), $"scenario-legacy-{Guid.NewGuid():N}.json");
        try
        {
            var vehicle = new Vehicle(Meters.Create(3), Meters.Create(2.5), 10, Kph.Create(60));
            var state = new ScenarioState(
                vehicle,
                0.5,
                new[] { new EdgeId(4) },
                new Dictionary<EdgeId, int> { [new EdgeId(5)] = 300 },
                new NodeId(1),
                new NodeId(2),
                "moscow.graph.bin",
                new GraphBounds(55.64702, 37.81832, 55.69087, 37.892));
            ScenarioStore.Save(state, path);
            var loaded = ScenarioStore.Load(path);
            Check.Equal(true, loaded.Bounds is not null);
            Check.Equal(55.64702, loaded.Bounds!.Value.MinLat);
            Check.Equal(37.81832, loaded.Bounds.Value.MinLon);
            Check.Equal(55.69087, loaded.Bounds.Value.MaxLat);
            Check.Equal(37.892, loaded.Bounds.Value.MaxLon);

            File.WriteAllText(
                legacy,
                "{\"version\":1,\"load\":0.5,\"graphFile\":\"moscow.graph.bin\",\"vehicle\":{\"heightM\":3,\"widthM\":2.5,\"weightTonnes\":10,\"maxSpeedKph\":60,\"count\":1,\"headwaySeconds\":0}}");
            var old = ScenarioStore.Load(legacy);
            Check.Equal(true, old.Bounds is null);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            if (File.Exists(legacy))
            {
                File.Delete(legacy);
            }
        }
    }

    public static void ExporterGeoJsonPropertiesAndRoute()
    {
        var builder = new RoadGraphBuilder();
        var a = GeoPoint.Create(56.0, 92.0);
        var b = GeoPoint.Create(56.0, 92.001);
        builder.AddNode(a);
        builder.AddNode(b);
        builder.AddEdge(
            new NodeId(0), new NodeId(1), Meters.Create(1000), Kph.Create(60), 1, 0,
            VehiclesPerHour.Create(900), null, null, RoadClass.Primary, EdgeFlags.None, new[] { a, b });
        var graph = builder.Build();
        var route = new Route(new[] { new EdgeId(0) }, Seconds.Create(90), Meters.Create(1500));
        var vehicle = new Vehicle(Meters.Create(3), Meters.Create(2.5), 10, Kph.Create(60), count: 5, headway: Seconds.Create(2));

        var json = Exporter.RouteToGeoJson(graph, route, vehicle, 0.5);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Check.Equal("FeatureCollection", root.GetProperty("type").GetString());
        var feature = root.GetProperty("features")[0];
        Check.Equal("LineString", feature.GetProperty("geometry").GetProperty("type").GetString());
        Check.Equal(2, feature.GetProperty("geometry").GetProperty("coordinates").GetArrayLength());
        var properties = feature.GetProperty("properties");
        Check.Equal(1.5, properties.GetProperty("distanceKm").GetDouble());
        Check.Equal(1.5, properties.GetProperty("timeMin").GetDouble());
        Check.Equal(1, properties.GetProperty("segments").GetInt32());
        Check.Equal(3.0, properties.GetProperty("vehicleHeightM").GetDouble());
        Check.Equal(10.0, properties.GetProperty("vehicleWeightT").GetDouble());
        Check.Equal(5, properties.GetProperty("convoySize").GetInt32());
        Check.Equal(0.5, properties.GetProperty("load").GetDouble());
    }

    public static void ExporterRouteCsvAndEmptyFlowCsv()
    {
        var builder = new RoadGraphBuilder();
        builder.AddNode(GeoPoint.Create(56.0, 92.0));
        builder.AddNode(GeoPoint.Create(56.0, 92.001));
        builder.AddEdge(
            new NodeId(0), new NodeId(1), Meters.Create(1000), Kph.Create(60), 1, 0,
            VehiclesPerHour.Create(900), null, null, RoadClass.Primary, EdgeFlags.None,
            new[] { GeoPoint.Create(56.0, 92.0), GeoPoint.Create(56.0, 92.001) });
        var graph = builder.Build();
        var routes = new[]
        {
            new Route(new[] { new EdgeId(0) }, Seconds.Create(90), Meters.Create(1500)),
            new Route(Array.Empty<EdgeId>(), Seconds.Create(30), Meters.Create(500)),
        };

        var csv = Exporter.RoutesToCsv(graph, routes);
        Check.Equal(true, csv.Contains("route,distance_km,time_min,segments"));
        Check.Equal(true, csv.Contains("1,1.5,1.5,1"));
        Check.Equal(true, csv.Contains("2,0.5,0.5,0"));

        var empty = new FlowSolution(
            VehiclesPerHour.Create(0), Seconds.Zero, Seconds.Zero,
            new Dictionary<EdgeId, VehiclesPerHour>(), Array.Empty<FlowPath>(), true);
        Check.Equal(
            "edge,from_node,to_node,length_m,capacity_vph,flow_vph",
            Exporter.FlowToCsv(graph, empty).Trim());
    }

    public static void ExporterFlowCsvSortsAndUsesBaseCapacity()
    {
        var builder = new RoadGraphBuilder();
        var a = GeoPoint.Create(56.0, 92.0);
        var b = GeoPoint.Create(56.0, 92.001);
        var c = GeoPoint.Create(56.0, 92.002);
        builder.AddNode(a);
        builder.AddNode(b);
        builder.AddNode(c);
        builder.AddEdge(new NodeId(0), new NodeId(1), Meters.Create(100), Kph.Create(60), 1, 0,
            VehiclesPerHour.Create(900), null, null, RoadClass.Primary, EdgeFlags.None, new[] { a, b });
        builder.AddEdge(new NodeId(1), new NodeId(2), Meters.Create(100), Kph.Create(60), 1, 0,
            VehiclesPerHour.Create(800), null, null, RoadClass.Primary, EdgeFlags.None, new[] { b, c });
        var graph = builder.Build();
        var solution = new FlowSolution(
            VehiclesPerHour.Create(900),
            Seconds.Create(60),
            Seconds.Create(54000),
            new Dictionary<EdgeId, VehiclesPerHour>
            {
                [new EdgeId(0)] = VehiclesPerHour.Create(300),
                [new EdgeId(1)] = VehiclesPerHour.Create(600),
            },
            Array.Empty<FlowPath>(),
            true);

        var lines = Exporter.FlowToCsv(graph, solution)
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        Check.Equal(3, lines.Length);
        Check.Equal("1,1,2,100,800,600", lines[1]);
        Check.Equal("0,0,1,100,900,300", lines[2]);
    }

    private static Dictionary<string, string> Tags(params (string Key, string Value)[] pairs)
    {
        var tags = new Dictionary<string, string>();
        foreach (var (key, value) in pairs)
        {
            tags[key] = value;
        }

        return tags;
    }

    private static OsmExtract ExtractWithOneWay(OnewayMode oneway, EdgeFlags flags = EdgeFlags.None)
    {
        var extract = new OsmExtract();
        extract.Nodes[1] = GeoPoint.Create(56.0, 92.0);
        extract.Nodes[2] = GeoPoint.Create(56.002, 92.001);
        extract.Ways.Add(new RoadWay(
            10,
            new long[] { 1, 2 },
            new WayAttributes(
                RoadClass.Primary,
                Lanes: 2,
                Kph.Create(50),
                MaxHeight: Meters.Create(4.5),
                MaxWeight: 20,
                flags | EdgeFlags.Tunnel | EdgeFlags.Unpaved,
                oneway)));
        return extract;
    }
}
