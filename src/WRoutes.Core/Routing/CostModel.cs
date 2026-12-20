using WRoutes.Core.Domain;
using WRoutes.Core.Units;

namespace WRoutes.Core.Routing;

/// <summary>Вес ребра и поворота. Единственное место, где считается время.</summary>
public sealed class CostModel
{
    /// <summary>Скорость машины: ограничивает скорость ребра сверху.</summary>
    public Kph VehicleSpeed { get; init; } = Kph.Create(60);

    /// <summary>Средняя задержка на одном светофоре.</summary>
    public Seconds SignalDelay { get; init; } = Seconds.Create(15);

    public Seconds TurnStraight { get; init; } = Seconds.Create(0);

    public Seconds TurnRight { get; init; } = Seconds.Create(3);

    public Seconds TurnLeft { get; init; } = Seconds.Create(10);

    public Seconds TurnUturn { get; init; } = Seconds.Create(25);

    /// <summary>Во сколько раз загруженность снижает скорость при Load = 1.</summary>
    public double LoadFactor { get; init; } = 0.5;

    /// <summary>Минимальная скорость даже при максимальной загруженности, км/ч.</summary>
    public Kph MinimumSpeed { get; init; } = Kph.Create(5);

    /// <summary>Запас по высоте для проходимости, метры.</summary>
    public Meters HeightClearance { get; init; } = Meters.Create(0.3);

    /// <summary>Время проезда ребра с учётом загруженности и светофоров.</summary>
    public Seconds EdgeTime(Edge edge, double load)
    {
        var freeSpeed = Math.Min(edge.SpeedLimit.Value, VehicleSpeed.Value);
        var effective = Math.Max(freeSpeed * (1 - (LoadFactor * load)), MinimumSpeed.Value);
        var seconds = edge.Length.Value / (effective / 3.6);
        return Seconds.Create(seconds + (edge.Signals * SignalDelay.Value));
    }

    /// <summary>
    /// Штраф за поворот по азимутам подхода и отхода, градусы (по часовой стрелке от севера).
    /// </summary>
    public Seconds TurnTime(double approachBearing, double departureBearing)
    {
        var delta = Normalize(departureBearing - approachBearing);
        var magnitude = Math.Abs(delta);

        if (magnitude < 30)
        {
            return TurnStraight;
        }

        if (magnitude > 150)
        {
            return TurnUturn;
        }

        return delta > 0 ? TurnRight : TurnLeft;
    }

    private static double Normalize(double degrees)
    {
        var value = degrees % 360.0;
        if (value > 180.0)
        {
            value -= 360.0;
        }

        if (value < -180.0)
        {
            value += 360.0;
        }

        return value;
    }
}
