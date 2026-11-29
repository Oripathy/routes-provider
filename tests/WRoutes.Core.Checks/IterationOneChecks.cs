using WRoutes.Core.Domain;
using WRoutes.Core.Geo;
using WRoutes.Core.Units;
using WRoutes.Data.Osm;
using WRoutes.Data.Osm.Pbf;
using WRoutes.Data.Storage;

namespace WRoutes.Core.Checks;

/// <summary>Проверки разбора тегов OSM.</summary>
public static class TagChecks
{
    public static void MapsRoadClasses()
    {
        Check.Equal(true, TagMapping.TryRoadClass(new Dictionary<string, string> { ["highway"] = "primary" }, out var primary));
        Check.Equal(RoadClass.Primary, primary);

        Check.Equal(false, TagMapping.TryRoadClass(new Dictionary<string, string> { ["highway"] = "footway" }, out _));
        Check.Equal(true, TagMapping.TryRoadClass(new Dictionary<string, string> { ["highway"] = "residential" }, out var residential));
        Check.Equal(RoadClass.Residential, residential);
    }

    public static void ParsesHeight()
    {
        Check.Equal(3.5, TagMapping.ParseMaxHeight("3.5")!.Value.Value);
        Check.Equal(3.5, TagMapping.ParseMaxHeight("3.5 m")!.Value.Value);
        Check.Equal(4.2, TagMapping.ParseMaxHeight("4,2")!.Value.Value);
        Check.Equal<Meters?>(null, TagMapping.ParseMaxHeight("default"));
        Check.Equal<Meters?>(null, TagMapping.ParseMaxHeight("none"));
        Check.Equal<Meters?>(null, TagMapping.ParseMaxHeight("мусор"));
    }

    public static void ParsesSpeed()
    {
        Check.Equal(90.0, TagMapping.ResolveSpeed("90", RoadClass.Primary).Value);
        Check.Equal(60.0, TagMapping.ResolveSpeed("RU:urban", RoadClass.Primary).Value);
        Check.Equal(60.0, TagMapping.ResolveSpeed("60 km/h", RoadClass.Primary).Value);
        Check.Equal(90.0, TagMapping.ResolveSpeed(null, RoadClass.Primary).Value);
    }

    public static void ParsesLanesAndOneway()
    {
        Check.Equal((byte)2, TagMapping.ParseLanes("2", 1));
        Check.Equal((byte)1, TagMapping.ParseLanes(null, 1));
        Check.Equal((byte)4, TagMapping.ParseLanes("4;2", 1));

        Check.Equal(OnewayMode.Forward, TagMapping.ParseOneway(new Dictionary<string, string> { ["oneway"] = "yes" }));
        Check.Equal(OnewayMode.Backward, TagMapping.ParseOneway(new Dictionary<string, string> { ["oneway"] = "-1" }));
        Check.Equal(OnewayMode.Bidirectional, TagMapping.ParseOneway(new Dictionary<string, string>()));
        Check.Equal(
            OnewayMode.Forward,
            TagMapping.ParseOneway(new Dictionary<string, string> { ["junction"] = "roundabout" }));
    }

    public static void ParsesFlags()
    {
        var flags = TagMapping.ParseFlags(new Dictionary<string, string>
        {
            ["tunnel"] = "yes",
            ["bridge"] = "yes",
            ["surface"] = "gravel",
        });

        Check.Equal(true, flags.HasFlag(EdgeFlags.Tunnel));
        Check.Equal(true, flags.HasFlag(EdgeFlags.Bridge));
        Check.Equal(true, flags.HasFlag(EdgeFlags.Unpaved));
    }
}

/// <summary>Проверки сборки графа: разрезание путей и направления движения.</summary>
public static class GraphChecks
{
    public static void SplitsWayAtSharedNode()
    {
        var extract = Extract();
        var (graph, stats) = GraphBuilder.Build(extract);

        Check.Equal(3, graph.NodeCount);
        Check.Equal(4, graph.EdgeCount);
        Check.Equal(2, stats.WaysUsed);
    }

    public static void CreatesBothDirectionsAndGeometry()
    {
        var (graph, _) = GraphBuilder.Build(Extract());

        var first = graph.Edge(new EdgeId(0));
        var second = graph.Edge(new EdgeId(1));
        Check.Equal(first.From, second.To);
        Check.Equal(first.To, second.From);
        // Прямой участок 1-2-3 упрощается до двух точек: средняя не нужна.
        Check.Equal(2, first.GeometryPointCount);
        Check.Equal(true, first.Length.Value > 200 && first.Length.Value < 260);
    }

    public static void AppliesHeightAndSpeed()
    {
        var extract = Extract();
        var (graph, _) = GraphBuilder.Build(extract);

        var edge = graph.Edge(new EdgeId(0));
        Check.Equal(3.2, edge.MaxHeight!.Value.Value);
        Check.Equal(60.0, edge.SpeedLimit.Value);
        Check.Equal(900, edge.Capacity.Value);
    }

    public static void MeasuresGeometry()
    {
        var distance = GeoMath.DistanceMeters(GeoPoint.Create(0, 0), GeoPoint.Create(0, 1));
        Check.Equal(true, distance > 111_000 && distance < 111_400);
    }

    private static OsmExtract Extract()
    {
        var extract = new OsmExtract();
        extract.Nodes[1] = GeoPoint.Create(56.000, 92.000);
        extract.Nodes[2] = GeoPoint.Create(56.001, 92.000);
        extract.Nodes[3] = GeoPoint.Create(56.002, 92.000);
        extract.Nodes[4] = GeoPoint.Create(56.003, 92.000);

        extract.Ways.Add(Way(10, new long[] { 1, 2, 3 }, maxHeight: 3.2));
        extract.Ways.Add(Way(11, new long[] { 3, 4 }));

        return extract;
    }

    private static RoadWay Way(long id, long[] refs, double? maxHeight = null)
    {
        var attributes = new WayAttributes(
            RoadClass.Residential,
            Lanes: 1,
            Kph.Create(60),
            maxHeight is null ? null : Meters.Create(maxHeight.Value),
            MaxWeight: null,
            EdgeFlags.None,
            OnewayMode.Bidirectional);

        return new RoadWay(id, refs, attributes);
    }
}

/// <summary>Проверки чтения PBF на синтетическом файле.</summary>
public static class PbfChecks
{
    public static void ReadsNodesWaysAndSignals()
    {
        var directory = CheckTemp.Directory();
        try
        {
            var path = PbfFixture.Write(
                directory,
                new[]
                {
                    new PbfFixture.Node(1, 56.000, 92.000, false),
                    new PbfFixture.Node(2, 56.001, 92.000, true),
                    new PbfFixture.Node(3, 56.002, 92.000, false),
                    new PbfFixture.Node(4, 56.003, 92.000, false),
                },
                new[]
                {
                    new PbfFixture.Way(10, new long[] { 1, 2, 3 }, new Dictionary<string, string> { ["highway"] = "residential" }),
                    new PbfFixture.Way(11, new long[] { 3, 4 }, new Dictionary<string, string> { ["highway"] = "service", ["oneway"] = "yes" }),
                });

            var ways = OsmPbfReader.ReadWays(path);
            var nodes = OsmPbfReader.ReadNodes(path, ways.NeededNodes);
            ways.Nodes = nodes.Nodes;
            ways.Signals = nodes.Signals;

            var extract = ways;

            Check.Equal(4, extract.Nodes.Count);
            Check.Equal(2, extract.Ways.Count);
            Check.Equal(1, extract.Signals.Count);
            Check.Equal(true, extract.Signals.Contains(2));
            Check.Equal(true, Math.Abs(extract.Nodes[1].Lat - 56.000) < 1e-6);
            Check.Equal(3, extract.Ways[0].Refs.Length);

            var (graph, _) = GraphBuilder.Build(extract);
            Check.Equal(3, graph.NodeCount);
            Check.Equal(3, graph.EdgeCount);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

/// <summary>Проверки сохранения и загрузки графа.</summary>
public static class StorageChecks
{
    public static void RoundTripsGraph()
    {
        var directory = CheckTemp.Directory();
        var path = Path.Combine(directory, $"graph-{Guid.NewGuid():N}.bin");

        try
        {
            var (graph, _) = GraphBuilder.Build(BuildExtract());
            GraphStore.Save(graph, path);
            var loaded = GraphStore.Load(path);

            Check.Equal(graph.NodeCount, loaded.NodeCount);
            Check.Equal(graph.EdgeCount, loaded.EdgeCount);

            var original = graph.Edge(new EdgeId(0));
            var restored = loaded.Edge(new EdgeId(0));
            Check.Equal(true, Math.Abs(original.Length.Value - restored.Length.Value) < 0.01);
            Check.Equal(original.MaxHeight?.Value, restored.MaxHeight?.Value);
            Check.Equal(original.Class, restored.Class);
            Check.Equal(original.GeometryPointCount, restored.GeometryPointCount);
            Check.Equal(true, File.Exists(path));
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            Directory.Delete(directory, recursive: true);
        }
    }

    private static OsmExtract BuildExtract()
    {
        var extract = new OsmExtract();
        extract.Nodes[1] = GeoPoint.Create(56.000, 92.000);
        extract.Nodes[2] = GeoPoint.Create(56.001, 92.000);
        extract.Ways.Add(new RoadWay(
            10,
            new long[] { 1, 2 },
            new WayAttributes(
                RoadClass.Primary,
                Lanes: 2,
                Kph.Create(90),
                Meters.Create(3.5),
                MaxWeight: 20,
                EdgeFlags.None,
                OnewayMode.Bidirectional)));

        return extract;
    }
}
