using WRoutes.Core;

namespace WRoutes.Data.Storage;

/// <summary>
/// Прямоугольник в градусах для загрузки части графа. Границы включительные,
/// порядок не важен — нормализуется в конструкторе.
/// </summary>
public readonly record struct GraphBounds
{
    public GraphBounds(double minLat, double minLon, double maxLat, double maxLon)
    {
        MinLat = Math.Min(minLat, maxLat);
        MaxLat = Math.Max(minLat, maxLat);
        MinLon = Math.Min(minLon, maxLon);
        MaxLon = Math.Max(minLon, maxLon);
    }

    public double MinLat { get; }
    public double MinLon { get; }
    public double MaxLat { get; }
    public double MaxLon { get; }

    public bool Contains(double lat, double lon) =>
        lat >= MinLat && lat <= MaxLat && lon >= MinLon && lon <= MaxLon;

    /// <summary>Создаёт границы из двух углов; бросает, если координаты вне диапазона.</summary>
    public static GraphBounds FromCorners(double lat1, double lon1, double lat2, double lon2)
    {
        if (double.IsNaN(lat1) || double.IsNaN(lat2) || double.IsNaN(lon1) || double.IsNaN(lon2)
            || Math.Abs(lat1) > 90 || Math.Abs(lat2) > 90 || Math.Abs(lon1) > 180 || Math.Abs(lon2) > 180)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "границы области: координаты вне допустимого диапазона");
        }

        return new GraphBounds(lat1, lon1, lat2, lon2);
    }
}
