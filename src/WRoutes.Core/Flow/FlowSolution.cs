using WRoutes.Core.Domain;
using WRoutes.Core.Units;

namespace WRoutes.Core.Flow;

/// <summary>Маршрут потока: сколько машин в час идёт по такому набору участков.</summary>
public sealed record FlowPath(IReadOnlyList<EdgeId> Edges, VehiclesPerHour Flow);

/// <summary>
/// Решение по пропускной способности: сколько машин в час можно провести, какими участками
/// и во сколько это обходится в среднем на машину.
/// </summary>
public sealed class FlowSolution
{
    public FlowSolution(
        VehiclesPerHour value,
        Seconds averageTime,
        Seconds totalCost,
        IReadOnlyDictionary<EdgeId, VehiclesPerHour> perEdge,
        IReadOnlyList<FlowPath> paths,
        bool demandSatisfied)
    {
        Value = value;
        AverageTime = averageTime;
        TotalCost = totalCost;
        PerEdge = perEdge;
        Paths = paths;
        DemandSatisfied = demandSatisfied;
    }

    /// <summary>Суммарный поток, дошедший до цели, авт/ч.</summary>
    public VehiclesPerHour Value { get; }

    /// <summary>Среднее время одной машины в потоке.</summary>
    public Seconds AverageTime { get; }

    /// <summary>Суммарные затраты: поток × время по каждому участку.</summary>
    public Seconds TotalCost { get; }

    public IReadOnlyDictionary<EdgeId, VehiclesPerHour> PerEdge { get; }

    public IReadOnlyList<FlowPath> Paths { get; }

    /// <summary>Ложь, если запрошенный поток больше максимального.</summary>
    public bool DemandSatisfied { get; }
}
