using WRoutes.Core.Domain;
using WRoutes.Core.Units;

namespace WRoutes.Core.Scenarios;

/// <summary>
/// Сценарий: машина, перекрытия и переопределения ёмкости. Граф не копирует и не правит,
/// а применяется при запросе.
/// </summary>
public sealed class Scenario
{
    private double _load;

    public Scenario(Vehicle vehicle)
    {
        Vehicle = vehicle;
    }

    public Vehicle Vehicle { get; }

    /// <summary>Разрушенные и перекрытые участки.</summary>
    public HashSet<EdgeId> Blocked { get; } = new();

    /// <summary>Переопределения ёмкости: ремонт, реверс, ограничение.</summary>
    public Dictionary<EdgeId, VehiclesPerHour> CapacityOverrides { get; } = new();

    /// <summary>Загруженность дорог сценария, 0..1.</summary>
    public double Load
    {
        get => _load;
        set
        {
            if (value is < 0 or > 1 || double.IsNaN(value))
            {
                throw new CoreException(ErrorCode.InvalidScenario, "загруженность должна быть в диапазоне 0..1");
            }

            _load = value;
        }
    }

    public void Block(EdgeId edge) => Blocked.Add(edge);

    public void Unblock(EdgeId edge) => Blocked.Remove(edge);

    public void SetCapacity(EdgeId edge, VehiclesPerHour capacity) => CapacityOverrides[edge] = capacity;

    public void ClearCapacity(EdgeId edge) => CapacityOverrides.Remove(edge);
}
