using WRoutes.Core.Checks;

var checks = new (string Name, Action Body)[]
{
    ("Meters: NaN и бесконечность отклоняются", UnitsChecks.RejectsNonFiniteMeters),
    ("Seconds: отрицательное время отклоняется", UnitsChecks.RejectsNegativeTime),
    ("Единицы: корректные значения и переводы", UnitsChecks.KeepsValidValues),
    ("Единицы: сложение метров и секунд", UnitsChecks.AddsMetersAndSeconds),
    ("GeoPoint: диапазоны широты и долготы", UnitsChecks.ValidatesGeoPointRange),
    ("VehiclesPerHour: отрицательная интенсивность отклоняется", UnitsChecks.RejectsNegativeIntensity),
};

var failed = 0;
foreach (var (name, body) in checks)
{
    try
    {
        body();
        Console.WriteLine($"ok   {name}");
    }
    catch (Exception error)
    {
        failed++;
        Console.WriteLine($"FAIL {name}: {error.Message}");
    }
}

Console.WriteLine($"{checks.Length - failed}/{checks.Length} проверок пройдено");
return failed == 0 ? 0 : 1;
