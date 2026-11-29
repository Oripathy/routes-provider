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

    /// <summary>
    /// Упрощает ломаную алгоритмом Дугласа–Пекера: оставляет точки, которые описывают
    /// форму с заданной точностью. Концы сохраняются всегда. Расстояния считаются в метрах
    /// в локальной равнопромежуточной проекции — для участков дорог этого достаточно.
    /// </summary>
    public static List<Units.GeoPoint> Simplify(IReadOnlyList<Units.GeoPoint> points, double toleranceMeters)
    {
        if (points.Count < 3 || toleranceMeters <= 0)
        {
            return new List<Units.GeoPoint>(points);
        }

        var keep = new bool[points.Count];
        keep[0] = true;
        keep[^1] = true;
        SimplifyRange(points, 0, points.Count - 1, toleranceMeters, keep);

        var result = new List<Units.GeoPoint>(points.Count);
        for (var i = 0; i < points.Count; i++)
        {
            if (keep[i])
            {
                result.Add(points[i]);
            }
        }

        return result;
    }

    private static void SimplifyRange(
        IReadOnlyList<Units.GeoPoint> points,
        int first,
        int last,
        double toleranceMeters,
        bool[] keep)
    {
        if (last <= first + 1)
        {
            return;
        }

        var origin = points[first];
        var cosLat = Math.Cos(ToRadians(origin.Lat));
        var ax = 0.0;
        var ay = 0.0;
        var bx = (points[last].Lon - origin.Lon) * 111_320.0 * cosLat;
        var by = (points[last].Lat - origin.Lat) * 110_540.0;

        var best = -1;
        var bestDistance = 0.0;

        for (var i = first + 1; i < last; i++)
        {
            var px = (points[i].Lon - origin.Lon) * 111_320.0 * cosLat;
            var py = (points[i].Lat - origin.Lat) * 110_540.0;
            var distance = DistanceToSegment(px, py, ax, ay, bx, by);
            if (distance > bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }

        if (best < 0 || bestDistance <= toleranceMeters)
        {
            return;
        }

        keep[best] = true;
        SimplifyRange(points, first, best, toleranceMeters, keep);
        SimplifyRange(points, best, last, toleranceMeters, keep);
    }

    private static double DistanceToSegment(double px, double py, double ax, double ay, double bx, double by)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var lengthSquared = (dx * dx) + (dy * dy);

        if (lengthSquared < 1e-9)
        {
            return Math.Sqrt(((px - ax) * (px - ax)) + ((py - ay) * (py - ay)));
        }

        var t = Math.Clamp((((px - ax) * dx) + ((py - ay) * dy)) / lengthSquared, 0, 1);
        var x = ax + (t * dx);
        var y = ay + (t * dy);
        return Math.Sqrt(((px - x) * (px - x)) + ((py - y) * (py - y)));
    }
}
