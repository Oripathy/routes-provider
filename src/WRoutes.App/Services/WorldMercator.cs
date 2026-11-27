using WRoutes.Core.Units;

namespace WRoutes.App.Services;

/// <summary>Перевод координат WGS84 в мировые метры Меркатора (система координат Mapsui).</summary>
public static class WorldMercator
{
    public const double MaxExtent = 20037508.342789244;

    public static (double X, double Y) FromGeo(GeoPoint point)
    {
        var x = point.Lon * MaxExtent / 180.0;
        var y = Math.Log(Math.Tan((90.0 + point.Lat) * Math.PI / 360.0)) * MaxExtent / Math.PI;
        return (x, y);
    }

    public static GeoPoint ToGeo(double x, double y)
    {
        var lon = x * 180.0 / MaxExtent;
        var lat = (Math.Atan(Math.Exp(y * Math.PI / MaxExtent)) * 360.0 / Math.PI) - 90.0;
        return GeoPoint.Create(
            Math.Clamp(lat, -85.0, 85.0),
            Math.Clamp(lon, -180.0, 180.0));
    }
}
