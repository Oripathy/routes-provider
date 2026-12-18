using System.Globalization;
using WRoutes.Core.Geo;
using WRoutes.Core.Units;

namespace WRoutes.Core.Checks;

/// <summary>Проверки сборки GeoJSON для слоёв MapLibre.</summary>
public static class GeoJsonChecks
{
    public static void PointUsesLonLatOrder()
    {
        var feature = GeoJsonBuilder.PointFeature(GeoPoint.Create(56.01, 92.87), "{\"kind\":\"a\"}");
        Check.Equal(true, feature.Contains("\"coordinates\":[92.87,56.01]"));
        Check.Equal(true, feature.Contains("\"properties\":{\"kind\":\"a\"}"));
        Check.Equal(true, feature.Contains("\"type\":\"Point\""));
    }

    public static void LineAndCollectionAreValidJson()
    {
        var line = GeoJsonBuilder.LineFeature(new[]
        {
            GeoPoint.Create(56.0, 92.0),
            GeoPoint.Create(56.1, 92.1),
        });
        var collection = GeoJsonBuilder.Collection(new[] { line, line });

        Check.Equal(true, line.Contains("\"type\":\"LineString\""));
        Check.Equal(true, line.Contains("[[92,56],[92.1,56.1]]"));
        Check.Equal(true, collection.StartsWith("{\"type\":\"FeatureCollection\",\"features\":["));
        Check.Equal(true, collection.EndsWith("]}"));
        Check.Equal(GeoJsonBuilder.Empty, GeoJsonBuilder.Collection(Array.Empty<string>()));
    }

    public static void FormattingIsCultureIndependent()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var feature = GeoJsonBuilder.PointFeature(GeoPoint.Create(56.5, 92.25), "{}");
            Check.Equal(true, feature.Contains("[92.25,56.5]"));
            Check.Equal(false, feature.Contains("92,25"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
