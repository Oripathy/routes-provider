using WRoutes.Core.Domain;
using WRoutes.Core.Units;

namespace WRoutes.Data.Osm;

/// <summary>Путь OSM, прошедший фильтр по тегу <c>highway</c>.</summary>
public sealed class OsmWay
{
    public OsmWay(long id, long[] refs, Dictionary<string, string> tags)
    {
        Id = id;
        Refs = refs;
        Tags = tags;
    }

    public long Id { get; }

    public long[] Refs { get; }

    public Dictionary<string, string> Tags { get; }
}

/// <summary>Всё, что нужно для сборки графа, прочитанное из PBF.</summary>
public sealed class OsmExtract
{
    public Dictionary<long, GeoPoint> Nodes { get; } = new();

    public HashSet<long> Signals { get; } = new();

    public List<OsmWay> Ways { get; } = new();

    public long NodeRecords { get; set; }

    public long WayRecords { get; set; }

    public long SkippedWays { get; set; }

    /// <summary>Число узлов в OSM, встреченных в путях: показывает плотность данных.</summary>
    public int SampledNodes => Nodes.Count;
}
