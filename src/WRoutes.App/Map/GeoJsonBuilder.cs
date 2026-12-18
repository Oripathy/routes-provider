using System.Globalization;
using System.Text;
using WRoutes.Core.Units;

namespace WRoutes.App.MapHost;

/// <summary>Сборка GeoJSON для слоёв MapLibre: координаты в WGS84, порядок [долгота, широта].</summary>
public static class GeoJsonBuilder
{
    public const string Empty = "{\"type\":\"FeatureCollection\",\"features\":[]}";

    public static string LineFeature(IEnumerable<GeoPoint> points, string properties = "{}")
    {
        var builder = new StringBuilder(256);
        builder.Append("{\"type\":\"Feature\",\"properties\":").Append(properties)
            .Append(",\"geometry\":{\"type\":\"LineString\",\"coordinates\":[");
        AppendCoordinates(builder, points);
        builder.Append("]}}");
        return builder.ToString();
    }

    public static string PointFeature(GeoPoint point, string properties)
    {
        var builder = new StringBuilder(128);
        builder.Append("{\"type\":\"Feature\",\"properties\":").Append(properties)
            .Append(",\"geometry\":{\"type\":\"Point\",\"coordinates\":[");
        builder.Append(Format(point.Lon)).Append(',').Append(Format(point.Lat));
        builder.Append("]}}");
        return builder.ToString();
    }

    public static string Collection(IEnumerable<string> features)
    {
        var builder = new StringBuilder();
        builder.Append("{\"type\":\"FeatureCollection\",\"features\":[");
        var first = true;
        foreach (var feature in features)
        {
            if (!first)
            {
                builder.Append(',');
            }

            first = false;
            builder.Append(feature);
        }

        builder.Append("]}");
        return builder.ToString();
    }

    public static string LineCollection(IEnumerable<IEnumerable<GeoPoint>> lines)
    {
        var features = new List<string>();
        foreach (var line in lines)
        {
            features.Add(LineFeature(line));
        }

        return Collection(features);
    }

    private static void AppendCoordinates(StringBuilder builder, IEnumerable<GeoPoint> points)
    {
        var first = true;
        foreach (var point in points)
        {
            if (!first)
            {
                builder.Append(',');
            }

            first = false;
            builder.Append('[').Append(Format(point.Lon)).Append(',').Append(Format(point.Lat)).Append(']');
        }
    }

    private static string Format(double value) => value.ToString("0.#########", CultureInfo.InvariantCulture);
}
