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

    ("Единицы: отрицательные и нечисловые отклоняются", CoreCoverageChecks.UnitsRejectInvalidAndAllowZero),
    ("Геометрия: расстояние, длина пути и азимуты", CoreCoverageChecks.GeoMathDistancePathAndBearings),
    ("Геометрия: упрощение коротких линий и допуск", CoreCoverageChecks.SimplifyHandlesShortLinesAndTolerance),
    ("Меркатор: прямое и обратное преобразование", CoreCoverageChecks.WorldMercatorRoundTrips),
    ("Стиль карты: шаблоны light/dark и override", CoreCoverageChecks.MapStyleLoaderResolvesTemplatesAndOverrides),
    ("Стоимость: штрафы поворотов и границы", CoreCoverageChecks.CostModelTurnsAndThresholds),
    ("Стоимость: загрузка, светофоры, минимальная скорость", CoreCoverageChecks.CostModelEdgeTimeLoadSignalsAndMinimumSpeed),
    ("Проходимость: границы высоты и массы, причины", CoreCoverageChecks.PassabilityHeightAndWeightBoundaries),
    ("Сценарий: загрузка, перекрытия, ёмкости", CoreCoverageChecks.ScenarioLoadAndOverrides),
    ("Маршрут: тот же узел и одностороннее движение", CoreCoverageChecks.PathFinderSameNodeAndOneWay),
    ("Штрафные альтернативы: крайние случаи", CoreCoverageChecks.PenaltyAlternativesEdgeCases),
    ("Колонна: override ёмкости и загруженность", CoreCoverageChecks.ConvoyOverrideAndLoad),
    ("Поток: спрос, исток=сток, загрузка, ёмкости", CoreCoverageChecks.FlowDemandSourceSinkAndLoad),
    ("Поток: разложение и сумма по рёбрам", CoreCoverageChecks.FlowPerEdgeAndDecomposition),

    ("Теги: классы дорог и отказы", DataCoverageChecks.TagMappingRoadClassesAndRejections),
    ("Теги: числа, полосы, скорости", DataCoverageChecks.TagMappingNumbersAndSpeeds),
    ("Теги: односторонние, флаги, светофоры", DataCoverageChecks.TagMappingOnewayFlagsAndSignals),
    ("Теги: разбор дороги целиком", DataCoverageChecks.TagMappingParsesWholeRoadWay),
    ("Дороги: таблицы скоростей, полос, ёмкостей", DataCoverageChecks.RoadDefaultsTables),
    ("Граф: односторонние, разворот, атрибуты", DataCoverageChecks.GraphBuilderOneWayAndAttributes),
    ("Граф: светофоры на концах пути", DataCoverageChecks.GraphBuilderSignalsAtWayEnds),
    ("Хранилище: плохие файлы и границы", DataCoverageChecks.GraphStoreRejectsBadFilesAndBounds),
    ("Хранилище: все поля ребра и узла", DataCoverageChecks.GraphStoreRoundTripsEveryField),
    ("Хранилище: пустой граф и срез без рёбер", DataCoverageChecks.GraphStoreEmptyAndPartialSlice),
    ("Сценарий: битые файлы и ограничения значений", DataCoverageChecks.ScenarioStoreRejectsBrokenFilesAndClamps),
    ("Сценарий: State.ToScenario применяет всё", DataCoverageChecks.ScenarioStateToScenarioAppliesAll),
    ("Экспорт: GeoJSON свойства и координаты", DataCoverageChecks.ExporterGeoJsonPropertiesAndRoute),
    ("Экспорт: CSV маршрутов и пустой поток", DataCoverageChecks.ExporterRouteCsvAndEmptyFlowCsv),
    ("Экспорт: сортировка потока и базовая ёмкость", DataCoverageChecks.ExporterFlowCsvSortsAndUsesBaseCapacity),

    ("Оракул: случайные графы — Дейкстра, A*, Флойд", OracleChecks.RandomGraphsDijkstraAStarAndFloyd),
    ("Оракул: поток — разрезы и перебор путей", OracleChecks.RandomGraphsFlowAgainstOracles),
    ("Оракул: колонна — независимая формула", OracleChecks.RandomConvoyMatchesIndependentFormula),
    ("Оракул: случайные графы — roundtrip хранилища", OracleChecks.GraphStoreFuzzRoundtrip),
    ("Оракул: экспорт не зависит от культуры", OracleChecks.ExporterOracleStableUnderCulture),
    ("Ручной расчёт: маршрут, время, повороты, светофоры", OracleChecks.HandCalculatedRouteTimeAndPath),

    ("Конфиг: значения по умолчанию совпадают с моделью", ConfigChecks.DefaultsMatchCurrentModel),
    ("Конфиг: проверка недопустимых значений", ConfigChecks.ValidationRejectsBadValues),
    ("Конфиг: JSON roundtrip и отсутствие файла", ConfigChecks.JsonRoundtripAndMissingFile),
    ("Конфиг: битый JSON и неверные значения", ConfigChecks.BrokenJsonAndInvalidFileRejected),
    ("Конфиг: влияет на время, запас высоты и поток", ConfigChecks.ConfigChangesCostPassabilityAndFlow),

    ("Адреса: форматирование и нормализация ё/е", AddressChecks.AddressTextFormatsAndNormalizes),
    ("Адреса: поиск подсказок и ранжирование", AddressChecks.AddressIndexSearchRanksAndNormalizes),
    ("Адреса: сохранение, загрузка, битый файл", AddressChecks.AddressStoreRoundtripAndCorruptFile),

    ("Сценарий: границы среза сохраняются и загружаются", DataCoverageChecks.ScenarioStoreRoundTripsSliceBounds),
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
