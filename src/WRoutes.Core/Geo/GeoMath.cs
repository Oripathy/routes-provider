using WRoutes.Core;

namespace WRoutes.Core.Geo;

/// <summary>Геометрия на сфере: расстояния и азимуты.</summary>
public static class GeoMath
{
    private const double EarthRadiusMeters = 6_371_008.8;

    /// <summary>Расстояние по хаверсинусу.</summary>
    public static double DistanceMeters(Units.GeoPoint a, Units.GeoPoint b)
    {
        var lat1 = ToRadians(a.Lat);
        var lat2 = ToRadians(b.Lat);
        var deltaLat = lat2 - lat1;
        var deltaLon = ToRadians(b.Lon - a.Lon);

        var sinLat = Math.Sin(deltaLat / 2);
        var sinLon = Math.Sin(deltaLon / 2);
        var h = (sinLat * sinLat) + (Math.Cos(lat1) * Math.Cos(lat2) * sinLon * sinLon);

        return 2 * EarthRadiusMeters * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    /// <summary>Длина ломаной в метрах.</summary>
    public static double PathLengthMeters(ReadOnlySpan<Units.GeoPoint> points)
    {
        if (points.Length < 2)
        {
            return 0;
        }

        var total = 0.0;
        for (var i = 1; i < points.Length; i++)
        {
            total += DistanceMeters(points[i - 1], points[i]);
        }

        return total;
    }

    /// <summary>Азимут из первой точки во вторую, градусы 0..360.</summary>
    public static double BearingDegrees(Units.GeoPoint from, Units.GeoPoint to)
    {
        var lat1 = ToRadians(from.Lat);
        var lat2 = ToRadians(to.Lat);
        var deltaLon = ToRadians(to.Lon - from.Lon);

        var y = Math.Sin(deltaLon) * Math.Cos(lat2);
        var x = (Math.Cos(lat1) * Math.Sin(lat2)) - (Math.Sin(lat1) * Math.Cos(lat2) * Math.Cos(deltaLon));
        var degrees = Math.Atan2(y, x) * 180.0 / Math.PI;
        return (degrees + 360.0) % 360.0;
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180.0;
}
