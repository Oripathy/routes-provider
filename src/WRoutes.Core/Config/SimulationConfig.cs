using WRoutes.Core.Routing;
using WRoutes.Core.Units;

namespace WRoutes.Core.Config;

/// <summary>Настраиваемые параметры расчёта. Хранятся в WRoutes.config.json рядом с exe.</summary>
public sealed class SimulationConfig
{
    /// <summary>Задержка на одном светофоре, секунды.</summary>
    public double SignalDelaySeconds { get; set; } = 15;

    public double TurnStraightSeconds { get; set; }

    public double TurnRightSeconds { get; set; } = 3;

    public double TurnLeftSeconds { get; set; } = 10;

    public double TurnUturnSeconds { get; set; } = 25;

    /// <summary>Насколько загруженность снижает скорость при Load = 1 (0..1).</summary>
    public double LoadFactor { get; set; } = 0.5;

    /// <summary>Минимальная скорость при максимальной загруженности, км/ч.</summary>
    public double MinimumSpeedKph { get; set; } = 5;

    /// <summary>Запас по высоте для проезда под ограничением, метры.</summary>
    public double HeightClearanceMeters { get; set; } = 0.3;

    /// <summary>Сколько вариантов маршрута показывать (включая основной), 1..10.</summary>
    public int AlternativeRoutes { get; set; } = 3;

    /// <summary>Во сколько раз штрафуются рёбра найденного маршрута при поиске альтернатив, > 1.</summary>
    public double AlternativePenaltyFactor { get; set; } = 3;

    public SimulationConfig Clone() => (SimulationConfig)MemberwiseClone();

    /// <summary>Проверяет значения; при ошибке бросает CoreException(InvalidScenario).</summary>
    public void Validate()
    {
        RequireTime(SignalDelaySeconds, "задержка светофора");
        RequireTime(TurnStraightSeconds, "время прямого проезда");
        RequireTime(TurnRightSeconds, "время правого поворота");
        RequireTime(TurnLeftSeconds, "время левого поворота");
        RequireTime(TurnUturnSeconds, "время разворота");
        RequireTime(HeightClearanceMeters, "запас по высоте");

        if (!double.IsFinite(LoadFactor) || LoadFactor is < 0 or > 1)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "влияние загруженности должно быть числом от 0 до 1");
        }

        if (!double.IsFinite(MinimumSpeedKph) || MinimumSpeedKph <= 0)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "минимальная скорость должна быть положительным числом");
        }

        if (AlternativeRoutes is < 1 or > 10)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "число вариантов маршрута должно быть от 1 до 10");
        }

        if (!double.IsFinite(AlternativePenaltyFactor) || AlternativePenaltyFactor <= 1)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "штраф альтернатив должен быть числом больше 1");
        }
    }

    /// <summary>Собирает CostModel с этими параметрами и заданной скоростью машины.</summary>
    public CostModel ToCostModel(double vehicleSpeedKph) => new()
    {
        VehicleSpeed = Kph.Create(vehicleSpeedKph),
        SignalDelay = Seconds.Create(SignalDelaySeconds),
        TurnStraight = Seconds.Create(TurnStraightSeconds),
        TurnRight = Seconds.Create(TurnRightSeconds),
        TurnLeft = Seconds.Create(TurnLeftSeconds),
        TurnUturn = Seconds.Create(TurnUturnSeconds),
        LoadFactor = LoadFactor,
        MinimumSpeed = Kph.Create(MinimumSpeedKph),
        HeightClearance = Meters.Create(HeightClearanceMeters),
    };

    private static void RequireTime(double value, string name)
    {
        if (!double.IsFinite(value) || value < 0)
        {
            throw new CoreException(ErrorCode.InvalidScenario, $"{name}: нужно неотрицательное число");
        }
    }
}
