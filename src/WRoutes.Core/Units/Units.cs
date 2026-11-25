namespace WRoutes.Core.Units;

/// <summary>Проверки, общие для всех единиц измерения.</summary>
internal static class Validation
{
    /// <summary>Требует конечное неотрицательное число.</summary>
    internal static double NonNegative(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            throw new CoreException(ErrorCode.NotFinite, "значение должно быть конечным числом");
        }

        if (value < 0)
        {
            throw new CoreException(ErrorCode.Negative, "значение не может быть отрицательным");
        }

        return value;
    }
}

/// <summary>Длина в метрах.</summary>
public readonly record struct Meters
{
    private Meters(double value) => Value = value;

    public double Value { get; }

    public static Meters Zero => new(0);

    public static Meters Create(double value) => new(Validation.NonNegative(value));

    public double Kilometers => Value / 1000.0;

    public static Meters operator +(Meters a, Meters b) => new(a.Value + b.Value);
}

/// <summary>Время в секундах.</summary>
public readonly record struct Seconds
{
    private Seconds(double value) => Value = value;

    public double Value { get; }

    public static Seconds Zero => new(0);

    public static Seconds Create(double value) => new(Validation.NonNegative(value));

    public double Minutes => Value / 60.0;

    public static Seconds operator +(Seconds a, Seconds b) => new(a.Value + b.Value);
}

/// <summary>Скорость в километрах в час.</summary>
public readonly record struct Kph
{
    private Kph(double value) => Value = value;

    public double Value { get; }

    public static Kph Create(double value) => new(Validation.NonNegative(value));

    public double MetersPerSecond => Value / 3.6;
}

/// <summary>Интенсивность движения: автомобилей в час.</summary>
public readonly record struct VehiclesPerHour(int Value)
{
    public static VehiclesPerHour Create(int value)
    {
        if (value < 0)
        {
            throw new CoreException(ErrorCode.Negative, "интенсивность не может быть отрицательной");
        }

        return new VehiclesPerHour(value);
    }
}
