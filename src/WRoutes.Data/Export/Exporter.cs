using System.Globalization;
using System.Text;
using WRoutes.Core.Domain;
using WRoutes.Core.Flow;
using WRoutes.Core.Routing;
using WRoutes.Core.Scenarios;

namespace WRoutes.Data.Export;

/// <summary>Экспорт результата: GeoJSON маршрута и таблицы CSV.</summary>
public static class Exporter
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    /// <summary>Маршрут как GeoJSON FeatureCollection: линия в WGS84 и свойства рейса.</summary>
    public static string RouteToGeoJson(RoadGraph graph, Route route, Vehicle vehicle, double load)
    {
        var coordinates = new StringBuilder();
        var points = CollectPoints(graph, route);
        for (var i = 0; i < points.Count; i++)
        {
            if (i > 0)
            {
                coordinates.Append(',');
            }

            coordinates.Append('[')
                .Append(points[i].Lon.ToString("0.######", Culture))
                .Append(',')
                .Append(points[i].Lat.ToString("0.######", Culture))
                .Append(']');
        }

        var properties = new StringBuilder()
            .Append("{\"distanceKm\":").Append(route.Distance.Kilometers.ToString("0.###", Culture))
            .Append(",\"timeMin\":").Append(route.Time.Minutes.ToString("0.###", Culture))
            .Append(",\"segments\":").Append(route.EdgeCount)
            .Append(",\"vehicleHeightM\":").Append(vehicle.Height.Value.ToString("0.##", Culture))
            .Append(",\"vehicleWeightT\":").Append(vehicle.WeightTonnes.ToString("0.##", Culture))
            .Append(",\"convoySize\":").Append(vehicle.Count)
            .Append(",\"load\":").Append(load.ToString("0.##", Culture))
            .Append('}');

        return "{\"type\":\"FeatureCollection\",\"features\":[{\"type\":\"Feature\",\"properties\":" +
               properties +
               ",\"geometry\":{\"type\":\"LineString\",\"coordinates\":[" +
               coordinates +
               "]}}]}";
    }

    /// <summary>Таблица вариантов маршрута.</summary>
    public static string RoutesToCsv(RoadGraph graph, IReadOnlyList<Route> routes)
    {
        var builder = new StringBuilder();
        builder.AppendLine("route,distance_km,time_min,segments");

        for (var i = 0; i < routes.Count; i++)
        {
            var route = routes[i];
            builder.Append(i + 1).Append(',')
                .Append(route.Distance.Kilometers.ToString("0.###", Culture)).Append(',')
                .Append(route.Time.Minutes.ToString("0.###", Culture)).Append(',')
                .Append(route.EdgeCount)
                .AppendLine();
        }

        return builder.ToString();
    }

    /// <summary>Таблица загруженности участков потоком.</summary>
    public static string FlowToCsv(RoadGraph graph, FlowSolution solution, Scenario? scenario = null)
    {
        var builder = new StringBuilder();
        builder.AppendLine("edge,from_node,to_node,length_m,capacity_vph,flow_vph");

        foreach (var (id, flow) in solution.PerEdge.OrderByDescending(pair => pair.Value.Value))
        {
            var edge = graph.Edge(id);
            var capacity = scenario is not null && scenario.CapacityOverrides.TryGetValue(id, out var overridden)
                ? overridden
                : edge.Capacity;
            builder.Append(id.Value).Append(',')
                .Append(edge.From.Value).Append(',')
                .Append(edge.To.Value).Append(',')
                .Append(edge.Length.Value.ToString("0.#", Culture)).Append(',')
                .Append(capacity.Value).Append(',')
                .Append(flow.Value)
                .AppendLine();
        }

        return builder.ToString();
    }

    private static List<Core.Units.GeoPoint> CollectPoints(RoadGraph graph, Route route)
    {
        var points = new List<Core.Units.GeoPoint>(route.EdgeCount * 3);

        foreach (var id in route.Edges)
        {
            foreach (var point in graph.Geometry(graph.Edge(id)))
            {
                if (points.Count == 0 || points[^1] != point)
                {
                    points.Add(point);
                }
            }
        }

        return points;
    }
}
