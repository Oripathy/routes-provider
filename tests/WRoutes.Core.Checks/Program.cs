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
    ("Срез: только узлы и рёбра внутри области", SliceChecks.KeepsOnlyInsideArea),
    ("Срез: пустая область отклоняется", SliceChecks.RejectsEmptyArea),
    ("Срез: границы нормализуются", SliceChecks.NormalizesBounds),
    ("GeoJSON: точка в порядке [долгота, широта]", GeoJsonChecks.PointUsesLonLatOrder),
    ("GeoJSON: линия и коллекция", GeoJsonChecks.LineAndCollectionAreValidJson),
    ("GeoJSON: формат не зависит от культуры", GeoJsonChecks.FormattingIsCultureIndependent),
    ("Граф: обратное ребро двусторонней дороги", ReverseEdgeChecks.FindsReverseEdge),
    ("Граф: у односторонней дороги обратного ребра нет", ReverseEdgeChecks.OneWayHasNoReverse),
    ("Светофор: на перекрёстке считается один раз", ReviewFixChecks.CountsJunctionSignalOnce),
    ("Альтернативы: время совпадает со стоимостью маршрута", ReviewFixChecks.AlternativeTimeMatchesCost),
    ("Альтернативы на большом графе: штрафной поиск", ReviewFixChecks.PenaltyAlternativesAreDistinctAndRealTime),
    ("Машина: нечисловая масса отклоняется", ReviewFixChecks.RejectsNonFiniteWeight),
    ("Сценарий: проверка идентификаторов графа", ReviewFixChecks.ValidatesScenarioAgainstGraph),
    ("Экспорт потока: эффективная ёмкость", ReviewFixChecks.FlowCsvUsesCapacityOverride),

    ("Время ребра: скорость, светофоры, загрузка", CostChecks.ComputesEdgeTime),
    ("Время ребра: загруженность замедляет", CostChecks.SlowsDownUnderLoad),
    ("Штрафы за поворот", CostChecks.AppliesTurnPenalties),
    ("Время ребра: скорость машины ограничивает", CostChecks.RespectsVehicleSpeed),

    ("Проходимость: высота с запасом", PassabilityChecks.BlocksByHeightWithClearance),
    ("Проходимость: масса и перекрытие", PassabilityChecks.BlocksByWeightAndDestroy),
    ("Проходимость: переопределение ёмкости", PassabilityChecks.AppliesCapacityOverride),
    ("Сценарий: проверка входных данных", PassabilityChecks.RejectsInvalidScenario),

    ("Маршрут: кратчайший путь", RouteChecks.FindsShortestRoute),
    ("Маршрут: объезд низкого моста", RouteChecks.DetoursAroundLowBridge),
    ("Маршрут: объезд перекрытия", RouteChecks.DetoursAroundBlockedEdge),
    ("Маршрут: A* совпадает с Дейкстрой", RouteChecks.AStarMatchesDijkstra),
    ("Маршрут: альтернативы без дублей", RouteChecks.ReturnsAlternatives),
    ("Маршрут: нет пути — пустой ответ", RouteChecks.ReturnsNothingWhenUnreachable),
    ("Маршрут: ближайший узел к точке", RouteChecks.FindsNearestNode),

    ("Граф: светофор на промежуточном узле", SignalChecks.CountsIntermediateTrafficSignal),

    ("Колонна: одиночная машина без растяжения", ConvoyChecks.SingleVehicleHasNoSpread),
    ("Колонна: узкое место задаёт интервал", ConvoyChecks.BottleneckSetsSpacingForWholeColumn),
    ("Колонна: собственный интервал может быть больше", ConvoyChecks.OwnHeadwayCanDominate),
    ("Колонна: нулевая ёмкость не делит на ноль", ConvoyChecks.ZeroCapacityIsCapped),

    ("Поток: Dinic использует оба маршрута", FlowChecks.DinicUsesBothRoutes),
    ("Поток: минимальная стоимость выбирает короткий", FlowChecks.MinCostFlowPicksShortRoute),
    ("Поток: МСМФ сохраняет величину и режет цену", FlowChecks.MinCostMaxFlowKeepsValueAndCutsCost),
    ("Поток: разложение совпадает с величиной", FlowChecks.DecompositionMatchesValue),
    ("Поток: перекрытие снижает пропускную способность", FlowChecks.BlockedRouteLowersThroughput),
    ("Поток: нет пути — ноль", FlowChecks.NoPathGivesZero),
    ("Поток: спрос больше максимума сообщается", FlowChecks.DemandAboveCapacityIsReported),

    ("Сценарий: сохранение и загрузка", ScenarioChecks.RoundTripsScenario),
    ("Сценарий: чужая версия отклоняется", ScenarioChecks.RejectsForeignVersion),
    ("Экспорт: GeoJSON с линией и свойствами", ScenarioChecks.GeoJsonHasLineAndProperties),
    ("Экспорт: CSV вариантов", ScenarioChecks.CsvHasHeaderAndRows),
    ("Экспорт: CSV потоков", ScenarioChecks.FlowCsvListsEdges),

    ("Геометрия: упрощение убирает прямые точки", PerformanceChecks.SimplifyDropsCollinearPoints),
    ("Геометрия: углы сохраняются", PerformanceChecks.SimplifyKeepsCorners),
    ("Геометрия: допуск соблюдается", PerformanceChecks.SimplifyRespectsTolerance),
    ("Хранилище: координаты квантуются", PerformanceChecks.StorageQuantizesCoordinates),
    ("Хранилище: геометрия сохраняется", PerformanceChecks.StorageRoundTripsGeometryCount),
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
