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
    /// <summary>Допуск упрощения геометрии, метры.</summary>
    public const double SimplifyToleranceMeters = 3.0;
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
            if (way.Refs.Length < 2)
            {
                waysSkipped++;
                continue;
            }

            if (!TryCollectGeometry(way, extract, out var points, out var refs) || points.Count < 2)
            {
                waysSkipped++;
                continue;
            }

            var attributes = way.Attributes;
            var capacity = RoadDefaults.Capacity(attributes.Class, attributes.Lanes);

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
                var raw = points.GetRange(segmentStart, i - segmentStart + 1);
                var length = Meters.Create(GeoMath.PathLengthMeters(raw.ToArray()));
                // Геометрия хранится упрощённой: для рисования и поворотов хватает 2 м,
                // а точек становится в разы меньше.
                var segment = GeoMath.Simplify(raw, SimplifyToleranceMeters);
                start = i;

                if (length.Value <= 0)
                {
                    continue;
                }

                var from = NodeFor(builder, nodeMap, extract, refs[segmentStart]);
                var to = NodeFor(builder, nodeMap, extract, refs[i]);
                // Светофор на перекрёстке считается один раз — при подъезде к нему.
                // Для прямого ребра это конечный узел (начальный уже учтён предыдущим
                // ребром), для обратного — наоборот, начальный узел сегмента.
                var forwardSignals = CountSignals(extract, refs, segmentStart + 1, i);
                var backwardSignals = CountSignals(extract, refs, segmentStart, i - 1);

                Emit(builder, from, to, length, attributes, capacity, forwardSignals, backwardSignals, segment);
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
            waysSkipped,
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
        WayAttributes attributes,
        VehiclesPerHour capacity,
        byte forwardSignals,
        byte backwardSignals,
        List<GeoPoint> segment)
    {
        var forward = segment.ToArray();

        if (attributes.Oneway != OnewayMode.Backward)
        {
            builder.AddEdge(
                from,
                to,
                length,
                attributes.Speed,
                attributes.Lanes,
                forwardSignals,
                capacity,
                attributes.MaxHeight,
                attributes.MaxWeight,
                attributes.Class,
                attributes.Flags,
                forward);
        }

        if (attributes.Oneway != OnewayMode.Forward)
        {
            var backward = (GeoPoint[])forward.Clone();
            Array.Reverse(backward);
            builder.AddEdge(
                to,
                from,
                length,
                attributes.Speed,
                attributes.Lanes,
                backwardSignals,
                capacity,
                attributes.MaxHeight,
                attributes.MaxWeight,
                attributes.Class,
                attributes.Flags,
                backward);
        }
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
        RoadWay way,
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

    private static Dictionary<long, int> CountNodeUsage(IEnumerable<RoadWay> ways)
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
