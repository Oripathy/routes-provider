using System.Globalization;
using WRoutes.Core;
using WRoutes.Core.Domain;
using WRoutes.Core.Units;

namespace WRoutes.Data.Osm;

/// <summary>Разрешённые направления движения по участку.</summary>
public enum OnewayMode
{
    Bidirectional,
    Forward,
    Backward,
}

/// <summary>Разбор тегов OSM. Вся «грязная» логика форматов собрана здесь.</summary>
public static class TagMapping
{
    /// <summary>Отображает тег <c>highway</c> в класс дороги; не-дороги возвращают <c>false</c>.</summary>
    public static bool TryRoadClass(IReadOnlyDictionary<string, string> tags, out RoadClass roadClass)
    {
        roadClass = RoadClass.Other;
        if (!tags.TryGetValue("highway", out var highway))
        {
            return false;
        }

        switch (highway)
        {
            case "motorway":
            case "motorway_link":
                roadClass = RoadClass.Motorway;
                return true;
            case "trunk":
            case "trunk_link":
                roadClass = RoadClass.Trunk;
                return true;
            case "primary":
            case "primary_link":
                roadClass = RoadClass.Primary;
                return true;
            case "secondary":
            case "secondary_link":
                roadClass = RoadClass.Secondary;
                return true;
            case "tertiary":
            case "tertiary_link":
                roadClass = RoadClass.Tertiary;
                return true;
            case "residential":
            case "living_street":
            case "unclassified":
            case "road":
                roadClass = RoadClass.Residential;
                return true;
            case "service":
                roadClass = RoadClass.Service;
                return true;
            case "track":
                roadClass = RoadClass.Track;
                return true;
            default:
                return false;
        }
    }

    /// <summary>Ограничение высоты в метрах. <c>default</c>, <c>none</c> и мусор дают <c>null</c>.</summary>
    public static Meters? ParseMaxHeight(string? value)
    {
        var number = ParseLeadingNumber(value);
        return number is > 0 ? Meters.Create(number.Value) : null;
    }

    /// <summary>Ограничение массы в тоннах.</summary>
    public static double? ParseMaxWeight(string? value)
    {
        var number = ParseLeadingNumber(value);
        return number is > 0 ? number : null;
    }

    /// <summary>Число полос; при отсутствии — значение по умолчанию.</summary>
    public static byte ParseLanes(string? value, byte fallback)
    {
        var number = ParseLeadingNumber(value);
        if (number is null)
        {
            return fallback;
        }

        var lanes = (int)Math.Round(number.Value);
        return (byte)Math.Clamp(lanes, 1, 12);
    }

    /// <summary>Ограничение скорости: число, «km/h» или известное обозначение (RU:urban и подобные).</summary>
    public static Kph ResolveSpeed(string? value, RoadClass roadClass)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return RoadDefaults.Speed(roadClass);
        }

        var normalized = value.Trim().ToLowerInvariant();
        switch (normalized)
        {
            case "none":
                return Kph.Create(130);
            case "walk":
                return Kph.Create(5);
            case "ru:urban":
            case "ru:living_street":
                return Kph.Create(60);
            case "ru:rural":
                return Kph.Create(90);
            case "ru:motorway":
                return Kph.Create(110);
        }

        var number = ParseLeadingNumber(normalized.Replace("km/h", string.Empty, StringComparison.Ordinal));
        return number is > 0 ? Kph.Create(number.Value) : RoadDefaults.Speed(roadClass);
    }

    /// <summary>Направление движения с учётом <c>oneway</c> и кругового движения.</summary>
    public static OnewayMode ParseOneway(IReadOnlyDictionary<string, string> tags)
    {
        if (tags.TryGetValue("junction", out var junction) && junction == "roundabout")
        {
            return OnewayMode.Forward;
        }

        if (!tags.TryGetValue("oneway", out var oneway))
        {
            return OnewayMode.Bidirectional;
        }

        return oneway.Trim().ToLowerInvariant() switch
        {
            "-1" or "reverse" => OnewayMode.Backward,
            "yes" or "true" or "1" => OnewayMode.Forward,
            _ => OnewayMode.Bidirectional,
        };
    }

    /// <summary>Флаги участка: тоннель, мост, покрытие, круговое движение.</summary>
    public static EdgeFlags ParseFlags(IReadOnlyDictionary<string, string> tags)
    {
        var flags = EdgeFlags.None;

        if (tags.TryGetValue("tunnel", out var tunnel) && IsTruthy(tunnel))
        {
            flags |= EdgeFlags.Tunnel;
        }

        if (tags.TryGetValue("bridge", out var bridge) && IsTruthy(bridge))
        {
            flags |= EdgeFlags.Bridge;
        }

        if (tags.TryGetValue("junction", out var junction) && junction == "roundabout")
        {
            flags |= EdgeFlags.Roundabout;
        }

        if (tags.TryGetValue("surface", out var surface))
        {
            switch (surface)
            {
                case "unpaved":
                case "gravel":
                case "ground":
                case "dirt":
                case "sand":
                case "grass":
                case "cobblestone":
                    flags |= EdgeFlags.Unpaved;
                    break;
            }
        }

        return flags;
    }

    /// <summary>Узел считается светофором, если помечен <c>highway=traffic_signals</c>.</summary>
    public static bool IsTrafficSignal(IReadOnlyDictionary<string, string> tags) =>
        tags.TryGetValue("highway", out var highway) && highway == "traffic_signals";

    /// <summary>
    /// Разбирает теги дороги в компактные атрибуты. Не-дороги возвращают <c>null</c>:
    /// пешеходные, велосипедные и служебные пути в граф не входят.
    /// </summary>
    public static WayAttributes? ParseRoadWay(IReadOnlyDictionary<string, string> tags)
    {
        if (!TryRoadClass(tags, out var roadClass))
        {
            return null;
        }

        var lanes = ParseLanes(tags.GetValueOrDefault("lanes"), RoadDefaults.Lanes(roadClass));
        var speed = ResolveSpeed(tags.GetValueOrDefault("maxspeed"), roadClass);
        var maxHeight = ParseMaxHeight(tags.GetValueOrDefault("maxheight"));
        var maxWeight = ParseMaxWeight(tags.GetValueOrDefault("maxweight"));
        var flags = ParseFlags(tags);
        var oneway = ParseOneway(tags);

        return new WayAttributes(roadClass, lanes, speed, maxHeight, maxWeight, flags, oneway);
    }

    private static bool IsTruthy(string value) =>
        value.Trim().ToLowerInvariant() is "yes" or "true" or "1";

    private static double? ParseLeadingNumber(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = value.Trim().Replace(',', '.');
        var end = 0;
        while (end < text.Length && (char.IsDigit(text[end]) || text[end] == '.'))
        {
            end++;
        }

        if (end == 0)
        {
            return null;
        }

        return double.TryParse(text[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;
    }
}

/// <summary>Скорости и ёмкости по классу дороги. Это допущения, а не измеренные величины.</summary>
public static class RoadDefaults
{
    /// <summary>Скорость по умолчанию, км/ч.</summary>
    public static Kph Speed(RoadClass roadClass) => Kph.Create(roadClass switch
    {
        RoadClass.Motorway => 110,
        RoadClass.Trunk => 100,
        RoadClass.Primary => 90,
        RoadClass.Secondary => 80,
        RoadClass.Tertiary => 70,
        RoadClass.Residential => 60,
        RoadClass.Service => 40,
        RoadClass.Track => 30,
        _ => 40,
    });

    /// <summary>Пропускная способность одной полосы, авт/ч.</summary>
    public static int LaneCapacity(RoadClass roadClass) => roadClass switch
    {
        RoadClass.Motorway => 1900,
        RoadClass.Trunk => 1800,
        RoadClass.Primary => 1600,
        RoadClass.Secondary => 1400,
        RoadClass.Tertiary => 1200,
        RoadClass.Residential => 900,
        RoadClass.Service => 600,
        RoadClass.Track => 200,
        _ => 800,
    };

    /// <summary>Число полос по умолчанию.</summary>
    public static byte Lanes(RoadClass roadClass) => roadClass switch
    {
        RoadClass.Motorway or RoadClass.Trunk => 2,
        _ => 1,
    };

    /// <summary>Итоговая ёмкость участка: полосы на полосовую ёмкость.</summary>
    public static VehiclesPerHour Capacity(RoadClass roadClass, byte lanes) =>
        VehiclesPerHour.Create(LaneCapacity(roadClass) * lanes);
}
