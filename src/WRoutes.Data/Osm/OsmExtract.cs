using WRoutes.Core.Domain;
using WRoutes.Core.Units;

namespace WRoutes.Data.Osm;

/// <summary>Разобранные атрибуты дороги: то, что нужно графу, и ничего лишнего.</summary>
public readonly record struct WayAttributes(
    RoadClass Class,
    byte Lanes,
    Kph Speed,
    Meters? MaxHeight,
    double? MaxWeight,
    EdgeFlags Flags,
    OnewayMode Oneway);

/// <summary>Дорога OSM с заранее разобранными тегами.</summary>
public sealed class RoadWay
{
    public RoadWay(long id, long[] refs, WayAttributes attributes)
    {
        Id = id;
        Refs = refs;
        Attributes = attributes;
    }

    public long Id { get; }

    public long[] Refs { get; }

    public WayAttributes Attributes { get; }
}

/// <summary>Адресная точка OSM: отдельный узел с тегами addr:*.</summary>
public sealed record OsmAddressNode(GeoPoint Position, string Text);

/// <summary>Здание/объект с адресными тегами; координата — центр его вершин.</summary>
public sealed record OsmAddressWay(long Id, long[] Refs, string Text);

/// <summary>
/// Результат прохода чтения. Первый проход заполняет <see cref="Ways"/> и
/// <see cref="NeededNodes"/>, второй — <see cref="Nodes"/> и <see cref="Signals"/>.
/// </summary>
public sealed class OsmExtract
{
    public List<RoadWay> Ways { get; } = new();

    public List<OsmAddressNode> AddressNodes { get; } = new();

    public List<OsmAddressWay> AddressWays { get; } = new();

    public Dictionary<long, GeoPoint> Nodes { get; set; } = new();

    public HashSet<long> Signals { get; set; } = new();

    /// <summary>Узлы, на которые ссылаются пути: второй проход читает только их.</summary>
    public HashSet<long> NeededNodes { get; } = new();

    public long NodeRecords { get; set; }

    public long WayRecords { get; set; }

    public long SkippedWays { get; set; }
}
