using WRoutes.Core.Domain;
using WRoutes.Core.Geo;
using WRoutes.Core.Units;

namespace WRoutes.Data.Osm;

/// <summary>Статистика сборки графа: по ней видно качество данных региона.</summary>
public sealed record GraphBuildStats(
    int WaysUsed,
    int WaysSkipped,
    int Nodes,
    int Edges,
    double LengthKm);

/// <summary>Собирает дорожный граф из путей OSM: разрезает в узлах пересечений и на концах.</summary>
public static class GraphBuilder
{
    public static (RoadGraph Graph, GraphBuildStats Stats) Build(OsmExtract extract)
    {
        var usage = CountNodeUsage(extract.Ways);
        var builder = new RoadGraphBuilder();
        var nodeMap = new Dictionary<long, NodeId>();
        var waysUsed = 0;
        var waysSkipped = 0;
        var totalLengthMeters = 0.0;

        foreach (var way in extract.Ways)
        {
            if (!TagMapping.TryRoadClass(way.Tags, out var roadClass) || way.Refs.Length < 2)
            {
                waysSkipped++;
                continue;
            }

            if (!TryCollectGeometry(way, extract, out var points, out var refs) || points.Count < 2)
            {
                waysSkipped++;
                continue;
            }

            var lanes = TagMapping.ParseLanes(way.Tags.GetValueOrDefault("lanes"), RoadDefaults.Lanes(roadClass));
            var speed = TagMapping.ResolveSpeed(way.Tags.GetValueOrDefault("maxspeed"), roadClass);
            var capacity = RoadDefaults.Capacity(roadClass, lanes);
            var maxHeight = TagMapping.ParseMaxHeight(way.Tags.GetValueOrDefault("maxheight"));
            var maxWeight = TagMapping.ParseMaxWeight(way.Tags.GetValueOrDefault("maxweight"));
            var flags = TagMapping.ParseFlags(way.Tags);
            var oneway = TagMapping.ParseOneway(way.Tags);

            var used = false;
            var start = 0;
            for (var i = 1; i < refs.Count; i++)
            {
                var isBoundary = i == refs.Count - 1 || usage[refs[i]] > 1;
                if (!isBoundary)
                {
                    continue;
                }

                var segmentStart = start;
                var segment = points.GetRange(segmentStart, i - segmentStart + 1);
                var length = Meters.Create(GeoMath.PathLengthMeters(segment.ToArray()));
                start = i;

                if (length.Value <= 0)
                {
                    continue;
                }

                var from = NodeFor(builder, nodeMap, extract, refs[segmentStart]);
                var to = NodeFor(builder, nodeMap, extract, refs[i]);

                var signals = CountSignals(extract, refs, segmentStart, i);

                Emit(builder, from, to, length, speed, lanes, signals, capacity, maxHeight, maxWeight, roadClass, flags, oneway, segment);
                totalLengthMeters += length.Value;
                used = true;
            }

            if (used)
            {
                waysUsed++;
            }
        }

        var graph = builder.Build();
        var stats = new GraphBuildStats(
            waysUsed,
            waysSkipped + (int)extract.SkippedWays,
            graph.NodeCount,
            graph.EdgeCount,
            totalLengthMeters / 1000.0);

        return (graph, stats);
    }

    private static void Emit(
        RoadGraphBuilder builder,
        NodeId from,
        NodeId to,
        Meters length,
        Kph speed,
        byte lanes,
        byte signals,
        VehiclesPerHour capacity,
        Meters? maxHeight,
        double? maxWeight,
        RoadClass roadClass,
        EdgeFlags flags,
        OnewayMode oneway,
        List<GeoPoint> segment)
    {
        var forward = segment.ToArray();

        if (oneway != OnewayMode.Backward)
        {
            builder.AddEdge(from, to, length, speed, lanes, signals, capacity, maxHeight, maxWeight, roadClass, flags, forward);
        }

        if (oneway != OnewayMode.Forward)
        {
            var backward = (GeoPoint[])forward.Clone();
            Array.Reverse(backward);
            builder.AddEdge(to, from, length, speed, lanes, signals, capacity, maxHeight, maxWeight, roadClass, flags, backward);
        }
    }

    /// <summary>Светофоры на участке: узлы между началом и концом отрезка.</summary>
    private static byte CountSignals(OsmExtract extract, List<long> refs, int start, int end)
    {
        if (extract.Signals.Count == 0)
        {
            return 0;
        }

        var count = 0;
        for (var i = start; i <= end; i++)
        {
            if (extract.Signals.Contains(refs[i]))
            {
                count++;
            }
        }

        return (byte)Math.Min(count, byte.MaxValue);
    }

    private static NodeId NodeFor(
        RoadGraphBuilder builder,
        Dictionary<long, NodeId> nodeMap,
        OsmExtract extract,
        long osmId)
    {
        if (nodeMap.TryGetValue(osmId, out var existing))
        {
            return existing;
        }

        var signals = extract.Signals.Contains(osmId) ? (byte)1 : (byte)0;
        var node = builder.AddNode(extract.Nodes[osmId], signals);
        nodeMap[osmId] = node;
        return node;
    }

    private static bool TryCollectGeometry(
        OsmWay way,
        OsmExtract extract,
        out List<GeoPoint> points,
        out List<long> refs)
    {
        points = new List<GeoPoint>(way.Refs.Length);
        refs = new List<long>(way.Refs.Length);

        foreach (var reference in way.Refs)
        {
            if (!extract.Nodes.TryGetValue(reference, out var point))
            {
                return false;
            }

            if (points.Count > 0 && points[^1] == point)
            {
                continue;
            }

            points.Add(point);
            refs.Add(reference);
        }

        return true;
    }

    private static Dictionary<long, int> CountNodeUsage(IEnumerable<OsmWay> ways)
    {
        var usage = new Dictionary<long, int>();
        foreach (var way in ways)
        {
            long previous = long.MinValue;
            foreach (var reference in way.Refs)
            {
                if (reference == previous)
                {
                    continue;
                }

                usage[reference] = usage.GetValueOrDefault(reference) + 1;
                previous = reference;
            }
        }

        return usage;
    }
}
