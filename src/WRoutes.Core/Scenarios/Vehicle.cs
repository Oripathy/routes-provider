using WRoutes.Core.Units;

namespace WRoutes.Core.Scenarios;

/// <summary>Машина или колонна: габариты, масса, скорость и параметры движения.</summary>
public sealed class Vehicle
{
    public Vehicle(
        Meters height,
        Meters width,
        double weightTonnes,
        Kph maxSpeed,
        int count = 1,
        Seconds headway = default)
    {
        if (height.Value <= 0 || width.Value <= 0)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "габариты машины должны быть больше нуля");
        }

        if (!double.IsFinite(weightTonnes))
        {
            throw new CoreException(ErrorCode.NotFinite, "масса машины должна быть конечным числом");
        }

        if (weightTonnes <= 0)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "масса машины должна быть больше нуля");
        }

        if (maxSpeed.Value <= 0)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "максимальная скорость должна быть больше нуля");
        }

        if (count < 1)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "в колонне должна быть хотя бы одна машина");
        }

        if (headway.Value < 0)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "интервал в колонне не может быть отрицательным");
        }

        Height = height;
        Width = width;
        WeightTonnes = weightTonnes;
        MaxSpeed = maxSpeed;
        Count = count;
        Headway = headway;
    }

    /// <summary>Высота с грузом, м.</summary>
    public Meters Height { get; }

    public Meters Width { get; }

    public double WeightTonnes { get; }

    public Kph MaxSpeed { get; }

    /// <summary>Число машин в колонне; для одиночной машины — 1.</summary>
    public int Count { get; }

    /// <summary>Интервал между машинами колонны.</summary>
    public Seconds Headway { get; }
}
