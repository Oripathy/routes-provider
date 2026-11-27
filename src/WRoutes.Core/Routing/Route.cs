using WRoutes.Core.Domain;
using WRoutes.Core.Units;

namespace WRoutes.Core.Routing;

/// <summary>Найденный маршрут: последовательность участков, время и расстояние.</summary>
public sealed class Route
{
    public Route(IReadOnlyList<EdgeId> edges, Seconds time, Meters distance)
    {
        Edges = edges;
        Time = time;
        Distance = distance;
    }

    public IReadOnlyList<EdgeId> Edges { get; }

    public Seconds Time { get; }

    public Meters Distance { get; }

    public int EdgeCount => Edges.Count;
}
