namespace WRoutes.Core.Units;

/// <summary>Географическая точка WGS84.</summary>
public readonly record struct GeoPoint(double Lat, double Lon)
{
    /// <summary>Создаёт точку, проверяя диапазоны широты и долготы.</summary>
    public static GeoPoint Create(double lat, double lon)
    {
        if (double.IsNaN(lat) || double.IsInfinity(lat) || double.IsNaN(lon) || double.IsInfinity(lon))
        {
            throw new CoreException(ErrorCode.NotFinite, "координаты должны быть конечными числами");
        }

        if (lat is < -90 or > 90 || lon is < -180 or > 180)
        {
            throw new CoreException(ErrorCode.OutOfRange, "координата вне допустимого диапазона");
        }

        return new GeoPoint(lat, lon);
    }
}
