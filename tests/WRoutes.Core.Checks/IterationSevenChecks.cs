using WRoutes.Core.Domain;
using WRoutes.Core.Geo;
using WRoutes.Core.Units;
using WRoutes.Data.Storage;

namespace WRoutes.Core.Checks;

/// <summary>Проверки производительности формата: упрощение геометрии и квантование координат.</summary>
public static class PerformanceChecks
{
    public static void SimplifyDropsCollinearPoints()
    {
        var points = new List<GeoPoint>
        {
            GeoPoint.Create(56.0, 92.0),
            GeoPoint.Create(56.0, 92.001),
            GeoPoint.Create(56.0, 92.002),
            GeoPoint.Create(56.0, 92.003),
            GeoPoint.Create(56.0, 92.004),
        };

        var simplified = GeoMath.Simplify(points, toleranceMeters: 2.0);

        Check.Equal(2, simplified.Count);
        Check.Equal(points[0], simplified[0]);
        Check.Equal(points[^1], simplified[^1]);
    }

    public static void SimplifyKeepsCorners()
    {
        var points = new List<GeoPoint>
        {
            GeoPoint.Create(56.000, 92.000),
            GeoPoint.Create(56.001, 92.000),
            GeoPoint.Create(56.001, 92.002),
        };

        var simplified = GeoMath.Simplify(points, toleranceMeters: 2.0);

        Check.Equal(3, simplified.Count);
    }

    public static void SimplifyRespectsTolerance()
    {
        // Точка на 1 м от прямой: при допуске 2 м её можно выбросить, при 0.5 м — нет.
        var points = new List<GeoPoint>
        {
            GeoPoint.Create(56.000, 92.000),
            GeoPoint.Create(56.00001, 92.001),
            GeoPoint.Create(56.0, 92.002),
        };

        Check.Equal(2, GeoMath.Simplify(points, toleranceMeters: 2.0).Count);
        Check.Equal(3, GeoMath.Simplify(points, toleranceMeters: 0.5).Count);
    }

    public static void StorageQuantizesCoordinates()
    {
        var directory = CheckTemp.Directory();
        var path = Path.Combine(directory, $"graph-quant-{Guid.NewGuid():N}.bin");

        try
        {
            var builder = new RoadGraphBuilder();
            var a = builder.AddNode(GeoPoint.Create(56.1234567, 92.7654321));
            var b = builder.AddNode(GeoPoint.Create(56.2234567, 92.8654321));
            builder.AddEdge(
                a,
                b,
                Meters.Create(12_345.6),
                Kph.Create(90),
                lanes: 2,
                signals: 1,
                VehiclesPerHour.Create(1800),
                maxHeight: Meters.Create(4.5),
                maxWeight: 20,
                RoadClass.Primary,
                EdgeFlags.Bridge,
                new[] { GeoPoint.Create(56.1234567, 92.7654321), GeoPoint.Create(56.2234567, 92.8654321) });

            var graph = builder.Build();
            GraphStore.Save(graph, path);
            var loaded = GraphStore.Load(path);

            var position = loaded.Position(new NodeId(0));
            Check.Equal(true, Math.Abs(position.Lat - 56.1234567) < 1e-6);
            Check.Equal(true, Math.Abs(position.Lon - 92.7654321) < 1e-6);

            var edge = loaded.Edge(new EdgeId(0));
            Check.Equal(true, Math.Abs(edge.Length.Value - 12_345.6) < 1);
            Check.Equal(true, edge.Flags.HasFlag(EdgeFlags.Bridge));
            Check.Equal(1800, edge.Capacity.Value);
            Check.Equal(true, Math.Abs(edge.MaxHeight!.Value.Value - 4.5) < 1e-3);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    public static void StorageRoundTripsGeometryCount()
    {
        var directory = CheckTemp.Directory();
        var path = Path.Combine(directory, $"graph-geo-{Guid.NewGuid():N}.bin");

        try
        {
            var builder = new RoadGraphBuilder();
            var a = builder.AddNode(GeoPoint.Create(56.0, 92.0));
            var b = builder.AddNode(GeoPoint.Create(56.0, 92.01));
            var geometry = new[]
            {
                GeoPoint.Create(56.0, 92.0),
                GeoPoint.Create(56.0, 92.005),
                GeoPoint.Create(56.0, 92.01),
            };

            builder.AddEdge(
                a, b, Meters.Create(700), Kph.Create(60), 1, 0,
                VehiclesPerHour.Create(900), null, null, RoadClass.Residential, EdgeFlags.None, geometry);

            GraphStore.Save(builder.Build(), path);
            var loaded = GraphStore.Load(path);
            var edge = loaded.Edge(new EdgeId(0));

            Check.Equal(3, edge.GeometryPointCount);
            Check.Equal(3, loaded.Geometry(edge).Length);
            Check.Equal(true, Math.Abs(loaded.Geometry(edge)[1].Lon - 92.005) < 1e-6);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
