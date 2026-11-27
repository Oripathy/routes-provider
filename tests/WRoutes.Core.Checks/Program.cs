using WRoutes.Core.Checks;

var checks = new (string Name, Action Body)[]
{
    ("Meters: NaN и бесконечность отклоняются", UnitsChecks.RejectsNonFiniteMeters),
    ("Seconds: отрицательное время отклоняется", UnitsChecks.RejectsNegativeTime),
    ("Единицы: корректные значения и переводы", UnitsChecks.KeepsValidValues),
    ("Единицы: сложение метров и секунд", UnitsChecks.AddsMetersAndSeconds),
    ("GeoPoint: диапазоны широты и долготы", UnitsChecks.ValidatesGeoPointRange),
    ("VehiclesPerHour: отрицательная интенсивность отклоняется", UnitsChecks.RejectsNegativeIntensity),

    ("Теги: классы дорог", TagChecks.MapsRoadClasses),
    ("Теги: ограничение высоты", TagChecks.ParsesHeight),
    ("Теги: скорость по умолчанию и тегам", TagChecks.ParsesSpeed),
    ("Теги: полосы и направление", TagChecks.ParsesLanesAndOneway),
    ("Теги: тоннель, мост, покрытие", TagChecks.ParsesFlags),

    ("Граф: разрез пути в общем узле", GraphChecks.SplitsWayAtSharedNode),
    ("Граф: оба направления и геометрия", GraphChecks.CreatesBothDirectionsAndGeometry),
    ("Граф: высота, скорость, ёмкость", GraphChecks.AppliesHeightAndSpeed),
    ("Геометрия: расстояние по сфере", GraphChecks.MeasuresGeometry),

    ("PBF: узлы, пути и светофоры", PbfChecks.ReadsNodesWaysAndSignals),
    ("Хранилище: сохранение и загрузка", StorageChecks.RoundTripsGraph),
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
