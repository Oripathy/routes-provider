using WRoutes.Core.Domain;
using WRoutes.Core.Routing;
using WRoutes.Core.Scenarios;
using WRoutes.Core.Units;

namespace WRoutes.Core.Convoy;

/// <summary>Участок маршрута глазами колонны.</summary>
public readonly record struct ConvoyLeg(
    EdgeId Edge,
    Seconds Travel,
    Seconds Spacing,
    VehiclesPerHour Capacity);

/// <summary>Узкое место: участок, который держит колонну сильнее всех.</summary>
public readonly record struct Bottleneck(EdgeId Edge, VehiclesPerHour Capacity, Seconds Spacing);

/// <summary>
/// Прохождение колонны по маршруту.
/// <para>
/// Модель: машины едут с интервалом не меньше собственного (headway) и не меньше, чем
/// позволяет ёмкость участка (3600 / ёмкость секунд между машинами). Самое узкое место
/// задаёт интервал для всей колонны: <c>Spacing = max по маршруту</c>. Тогда
/// <c>Arrival = сумма времени в пути + (N−1) × Spacing</c>, а ожидание — это растяжение
/// сверх собственного интервала колонны.
/// </para>
/// </summary>
public sealed class ConvoyTimeline
{
    public ConvoyTimeline(
        Seconds arrival,
        Seconds travel,
        Seconds waiting,
        IReadOnlyList<ConvoyLeg> legs,
        Bottleneck? bottleneck)
    {
        Arrival = arrival;
        Travel = travel;
        Waiting = waiting;
        Legs = legs;
        Bottleneck = bottleneck;
    }

    /// <summary>Когда последняя машина доедет до цели.</summary>
    public Seconds Arrival { get; }

    /// <summary>Суммарное время в пути без учёта растяжения колонны.</summary>
    public Seconds Travel { get; }

    /// <summary>Задержка из-за узких мест: растяжение сверх собственного интервала.</summary>
    public Seconds Waiting { get; }

    public IReadOnlyList<ConvoyLeg> Legs { get; }

    public Bottleneck? Bottleneck { get; }
}

/// <summary>Оценка прохождения колонны: единственное место, где считается это время.</summary>
public static class ConvoyEstimator
{
    /// <summary>Нижняя граница ёмкости, чтобы делить на ноль было нельзя.</summary>
    private const int MinimumCapacity = 1;

    public static ConvoyTimeline Estimate(RoadGraph graph, Route route, Scenario scenario, CostModel cost)
    {
        var vehicle = scenario.Vehicle;
        var vehicles = vehicle.Count;
        var departureHeadway = vehicle.Headway.Value;
        var passability = new Passability(scenario, cost.HeightClearance);

        var legs = new List<ConvoyLeg>(route.Edges.Count);
        var travel = 0.0;
        var spacing = 0.0;
        Bottleneck? bottleneck = null;

        foreach (var id in route.Edges)
        {
            var edge = graph.Edge(id);
            var legTravel = cost.EdgeTime(edge, scenario.Load).Value;
            var capacity = passability.Capacity(id, edge);

            var legSpacing = 0.0;
            if (vehicles > 1)
            {
                var capacitySpacing = 3600.0 / Math.Max(capacity.Value, MinimumCapacity);
                legSpacing = Math.Max(departureHeadway, capacitySpacing);

                if (bottleneck is null || legSpacing > spacing)
                {
                    spacing = legSpacing;
                    bottleneck = new Bottleneck(id, capacity, Seconds.Create(legSpacing));
                }
            }

            travel += legTravel;
            legs.Add(new ConvoyLeg(id, Seconds.Create(legTravel), Seconds.Create(legSpacing), capacity));
        }

        var spread = vehicles > 1 ? (vehicles - 1) * spacing : 0;
        var ownSpread = vehicles > 1 ? (vehicles - 1) * departureHeadway : 0;
        var waiting = Math.Max(0, spread - ownSpread);

        return new ConvoyTimeline(
            Seconds.Create(travel + spread),
            Seconds.Create(travel),
            Seconds.Create(waiting),
            legs,
            bottleneck);
    }
}
