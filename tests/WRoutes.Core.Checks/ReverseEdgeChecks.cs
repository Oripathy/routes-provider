using WRoutes.Core.Domain;
using WRoutes.Core.Units;

namespace WRoutes.Core.Checks;

/// <summary>Проверки поиска обратного ребра двусторонней дороги.</summary>
public static class ReverseEdgeChecks
{
    public static void FindsReverseEdge()
    {
        var builder = new RoadGraphBuilder();
        builder.AddNode(GeoPoint.Create(55.75, 37.60));
        builder.AddNode(GeoPoint.Create(55.76, 37.61));

        var forward = new[]
        {
            GeoPoint.Create(55.75, 37.60),
            GeoPoint.Create(55.755, 37.605),
            GeoPoint.Create(55.76, 37.61),
        };
        var backward = (GeoPoint[])forward.Clone();
        Array.Reverse(backward);

        var forwardId = builder.AddEdge(new NodeId(0), new NodeId(1), Meters.Create(1500), Kph.Create(60), 2, 0,
            VehiclesPerHour.Create(900), null, null, RoadClass.Primary, (EdgeFlags)0, forward);
        var backwardId = builder.AddEdge(new NodeId(1), new NodeId(0), Meters.Create(1500), Kph.Create(60), 2, 0,
            VehiclesPerHour.Create(900), null, null, RoadClass.Primary, (EdgeFlags)0, backward);
        var graph = builder.Build();

        Check.Equal(backwardId, graph.ReverseEdge(forwardId));
        Check.Equal(forwardId, graph.ReverseEdge(backwardId));
    }

    public static void OneWayHasNoReverse()
    {
        var builder = new RoadGraphBuilder();
        builder.AddNode(GeoPoint.Create(55.75, 37.60));
        builder.AddNode(GeoPoint.Create(55.76, 37.61));
        builder.AddEdge(new NodeId(0), new NodeId(1), Meters.Create(1500), Kph.Create(60), 1, 0,
            VehiclesPerHour.Create(600), null, null, RoadClass.Primary, (EdgeFlags)0,
            new[] { GeoPoint.Create(55.75, 37.60), GeoPoint.Create(55.76, 37.61) });
        var graph = builder.Build();

        Check.Equal<EdgeId?>(null, graph.ReverseEdge(new EdgeId(0)));
    }
}
