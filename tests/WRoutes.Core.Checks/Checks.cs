using WRoutes.Core;
using WRoutes.Core.Units;

namespace WRoutes.Core.Checks;

/// <summary>Провал проверки. Раннер печатает сообщение и возвращает ненулевой код.</summary>
public sealed class CheckFailedException : Exception
{
    public CheckFailedException(string message) : base(message)
    {
    }
}

/// <summary>Минимальные утверждения: без внешних пакетов, работают в любом окружении.</summary>
public static class Check
{
    public static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new CheckFailedException($"ожидалось {expected}, получено {actual}");
        }
    }

    public static TException Throws<TException>(Action action)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException expected)
        {
            return expected;
        }
        catch (Exception other)
        {
            throw new CheckFailedException($"ожидалось {typeof(TException).Name}, получено {other.GetType().Name}");
        }

        throw new CheckFailedException($"ожидалось {typeof(TException).Name}, исключения не было");
    }
}

/// <summary>Проверки единиц измерения.</summary>
public static class UnitsChecks
{
    public static void RejectsNonFiniteMeters()
    {
        Check.Equal(ErrorCode.NotFinite, Check.Throws<CoreException>(() => Meters.Create(double.NaN)).Code);
        Check.Equal(ErrorCode.NotFinite, Check.Throws<CoreException>(() => Meters.Create(double.PositiveInfinity)).Code);
    }

    public static void RejectsNegativeTime()
    {
        Check.Equal(ErrorCode.Negative, Check.Throws<CoreException>(() => Seconds.Create(-1)).Code);
    }

    public static void KeepsValidValues()
    {
        Check.Equal(1.5, Meters.Create(1500).Kilometers);
        Check.Equal(2.0, Seconds.Create(120).Minutes);
        Check.Equal(10.0, Kph.Create(36).MetersPerSecond);
        Check.Equal(600, VehiclesPerHour.Create(600).Value);
    }

    public static void AddsMetersAndSeconds()
    {
        Check.Equal(1.0, (Meters.Create(300) + Meters.Create(700)).Kilometers);
        Check.Equal(2.0, (Seconds.Create(30) + Seconds.Create(90)).Minutes);
    }

    public static void ValidatesGeoPointRange()
    {
        Check.Equal(56.01, GeoPoint.Create(56.01, 92.85).Lat);
        Check.Equal(ErrorCode.OutOfRange, Check.Throws<CoreException>(() => GeoPoint.Create(91, 0)).Code);
        Check.Equal(ErrorCode.OutOfRange, Check.Throws<CoreException>(() => GeoPoint.Create(0, -181)).Code);
        Check.Equal(ErrorCode.NotFinite, Check.Throws<CoreException>(() => GeoPoint.Create(double.NaN, 0)).Code);
    }

    public static void RejectsNegativeIntensity()
    {
        Check.Equal(ErrorCode.Negative, Check.Throws<CoreException>(() => VehiclesPerHour.Create(-1)).Code);
    }
}
