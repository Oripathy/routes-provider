using WRoutes.Core.Domain;
using WRoutes.Core.Units;
using WRoutes.Data.Storage;

namespace WRoutes.Core.Checks;

/// <summary>Проверки загрузки части графа по прямоугольнику.</summary>
public static class SliceChecks
{
    public static void KeepsOnlyInsideArea()
    {
        var path = Path.Combine(CheckTemp.Directory(), $"slice-{Guid.NewGuid():N}.bin");

        try
        {
            var builder = new RoadGraphBuilder();
            builder.AddNode(GeoPoint.Create(56.000, 92.800));
            builder.AddNode(GeoPoint.Create(56.005, 92.805));
            builder.AddNode(GeoPoint.Create(57.000, 93.800));
            builder.AddNode(GeoPoint.Create(57.005, 93.805));

            var inside = new[]
            {
                GeoPoint.Create(56.000, 92.800),
                GeoPoint.Create(56.002, 92.802),
                GeoPoint.Create(56.005, 92.805),
            };
            var outside = new[]
            {
                GeoPoint.Create(57.000, 93.800),
                GeoPoint.Create(57.002, 93.802),
                GeoPoint.Create(57.005, 93.805),
            };

            builder.AddEdge(new NodeId(0), new NodeId(1), Meters.Create(600), Kph.Create(60), 2, 0,
                VehiclesPerHour.Create(900), null, null, RoadClass.Primary, (EdgeFlags)0, inside);
            builder.AddEdge(new NodeId(1), new NodeId(0), Meters.Create(600), Kph.Create(60), 2, 0,
                VehiclesPerHour.Create(900), null, null, RoadClass.Primary, (EdgeFlags)0, inside);
            builder.AddEdge(new NodeId(2), new NodeId(3), Meters.Create(600), Kph.Create(60), 2, 0,
                VehiclesPerHour.Create(900), null, null, RoadClass.Primary, (EdgeFlags)0, outside);
            builder.AddEdge(new NodeId(1), new NodeId(2), Meters.Create(140_000), Kph.Create(90), 1, 0,
                VehiclesPerHour.Create(600), null, null, RoadClass.Trunk, (EdgeFlags)0, outside);

            var graph = builder.Build();
            GraphStore.Save(graph, path);

            var full = GraphStore.Load(path);
            Check.Equal(4, full.NodeCount);
            Check.Equal(4, full.EdgeCount);

            var slice = GraphStore.Load(path, new GraphBounds(55.990, 92.790, 56.020, 92.820));
            Check.Equal(2, slice.NodeCount);
            Check.Equal(2, slice.EdgeCount);

            for (var i = 0; i < slice.NodeCount; i++)
            {
                var position = slice.Node(new NodeId(i)).Position;
                Check.Equal(true, position.Lat is >= 55.990 and <= 56.020);
                Check.Equal(true, position.Lon is >= 92.790 and <= 92.820);
            }

            // Геометрия ребра внутри области сохраняется целиком.
            Check.Equal(3, slice.Geometry(slice.Edge(new EdgeId(0))).Length);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    public static void RejectsEmptyArea()
    {
        var path = Path.Combine(CheckTemp.Directory(), $"slice-{Guid.NewGuid():N}.bin");

        try
        {
            var builder = new RoadGraphBuilder();
            builder.AddNode(GeoPoint.Create(56.000, 92.800));
            builder.AddNode(GeoPoint.Create(56.005, 92.805));
            builder.AddEdge(new NodeId(0), new NodeId(1), Meters.Create(600), Kph.Create(60), 1, 0,
                VehiclesPerHour.Create(600), null, null, RoadClass.Primary, (EdgeFlags)0,
                new[] { GeoPoint.Create(56.000, 92.800), GeoPoint.Create(56.005, 92.805) });
            GraphStore.Save(builder.Build(), path);

            var error = Check.Throws<CoreException>(() =>
                GraphStore.Load(path, new GraphBounds(10.0, 10.0, 11.0, 11.0)));
            Check.Equal(ErrorCode.InvalidScenario, error.Code);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    public static void NormalizesBounds()
    {
        var bounds = GraphBounds.FromCorners(56.020, 92.820, 55.990, 92.790);
        Check.Equal(55.990, bounds.MinLat);
        Check.Equal(56.020, bounds.MaxLat);
        Check.Equal(92.790, bounds.MinLon);
        Check.Equal(92.820, bounds.MaxLon);
        Check.Equal(true, bounds.Contains(56.0, 92.8));
        Check.Equal(false, bounds.Contains(57.0, 93.8));
    }
}
