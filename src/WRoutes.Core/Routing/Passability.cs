using WRoutes.Core.Domain;
using WRoutes.Core.Scenarios;
using WRoutes.Core.Units;

namespace WRoutes.Core.Routing;

/// <summary>Почему участок нельзя проехать.</summary>
public enum BlockKind
{
    None,
    Destroyed,
    HeightLimit,
    WeightLimit,
    AccessDenied,
}

/// <summary>Причина блокировки с текстом для интерфейса.</summary>
public readonly record struct BlockReason(BlockKind Kind, string Text)
{
    public static BlockReason None => new(BlockKind.None, string.Empty);
}

/// <summary>Проходимость ребра под сценарий: один предикат, один смысл.</summary>
public sealed class Passability
{
    /// <summary>Запас по высоте: мост 3.2 м при машине 3.0 м считается проходимым только с запасом 0.3 м.</summary>
    public const double HeightClearance = 0.3;

    private readonly Scenario _scenario;
    private readonly Meters _heightClearance;

    public Passability(Scenario scenario, Meters? heightClearance = null)
    {
        _scenario = scenario;
        _heightClearance = heightClearance ?? Meters.Create(HeightClearance);
    }

    /// <summary>Проверяет ребро: перекрытие, высоту и массу.</summary>
    public bool IsBlocked(EdgeId id, Edge edge, out BlockReason reason)
    {
        if (_scenario.Blocked.Contains(id))
        {
            reason = new BlockReason(BlockKind.Destroyed, "участок перекрыт");
            return true;
        }

        var vehicle = _scenario.Vehicle;
        if (edge.MaxHeight is { } maxHeight && vehicle.Height.Value + _heightClearance.Value > maxHeight.Value)
        {
            reason = new BlockReason(
                BlockKind.HeightLimit,
                $"ограничение высоты {maxHeight.Value:0.0} м, машина {vehicle.Height.Value:0.0} м");
            return true;
        }

        if (edge.MaxWeight is { } maxWeight && vehicle.WeightTonnes > maxWeight)
        {
            reason = new BlockReason(
                BlockKind.WeightLimit,
                $"ограничение массы {maxWeight:0.0} т, машина {vehicle.WeightTonnes:0.0} т");
            return true;
        }

        reason = BlockReason.None;
        return false;
    }

    /// <summary>Ёмкость ребра с учётом переопределений сценария.</summary>
    public VehiclesPerHour Capacity(EdgeId id, Edge edge) =>
        _scenario.CapacityOverrides.TryGetValue(id, out var capacity) ? capacity : edge.Capacity;
}
