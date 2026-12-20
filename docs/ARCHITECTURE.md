# Архитектура: C# (.NET 10 + WPF + MapLibre Native)

Приложение для организации жизнеобеспечения населения в безопасном районе: маршрутизация
с ограничениями (высота, разрушения, светофоры, повороты), пропускная способность и время
прохождения колонны. Десктоп, без бэкенда, без сети в рантайме.

**Статус:** итерации 0–6 сделаны — OSM читается в два прохода, граф строится и сохраняется
в потоковом двоичном формате, маршрут считается с высотой, перекрытиями, светофорами и
поворотами, есть WPF-интерфейс, модель колонны с узкими местами, пропускная способность
(Dinic и поток минимальной стоимости), сохранение сценария и экспорт GeoJSON/CSV.
49 проверок зелёные. Итерация 7 сделана: self-contained сборка (`publish.cmd`, 74 МБ одним
файлом), офлайн-подложка из MBTiles для Монако и Сибирского округа (`tools/make-basemap.py`,
1590 тайлов на 16,8 МБ) и ускорение графа — 1035 МБ → 109 МБ, загрузка 15,4 с → 3,3 с.
Итерация 8: карта переведена на **MapLibre Native** (официальный `maplibre-native-ffi`, свой WPF-хост через `HwndHost`), офлайн-векторные тайлы OpenFreeMap (Красноярск z0–14, обзор СФО z0–8, ~53 МБ), клики/перекрытия/ёмкости/поток/маркеры — GeoJSON-слои; Mapsui и BruTile удалены, 60 проверок. Регион — Российская Федерация; проверено на Сибирском федеральном округе.

Итерация 9 (исправления по ревью): светофор на перекрёстке считается один раз, исправлено время
альтернатив Yen, сценарий проверяется на соответствие графу до применения, сбрасываются
устаревшие результаты при смене графа/сценария/правок, CSV потока пишет эффективную ёмкость,
двойной клик не ставит вторую точку, нечисловая масса отклоняется, добавлены проверки — 67/67.

Предыдущая версия на Rust сохранена в `legacy/rust-spike/` — как справка по модели домена,
не как рабочий код.

## 1. Границы

**Входит:** офлайн-граф дорог региона из OSM; маршрут с учётом высоты, веса, разрушений,
светофоров и поворотов; k-кратчайшие альтернативы; максимальная пропускная способность и
поток минимальной стоимости; время прохождения колонны и узкие места; сценарии с сохранением;
экспорт GeoJSON и CSV.

**Не входит (первая версия):** трафик в реальном времени; запреты поворотов из OSM-relations;
мультикоммодитный поток; редактирование графа в приложении; мобильные платформы; сервер.

## 2. Правила, которые держат модули

1. **Зависимости вниз:** `WRoutes.App → WRoutes.Data → WRoutes.Core`; `WRoutes.Import → WRoutes.Data`.
   Обратных ссылок нет.
2. **`WRoutes.Core` без IO.** Ни файлов, ни сети, ни UI, ни `DateTime.Now`. Только чистые функции.
3. **Единицы — типами.** `readonly record struct Meters(double)`, `Seconds`, `Kph`, `VehiclesPerHour`.
   Конструктор с проверкой, перепутать метры с минутами нельзя.
4. **Граф неизменяем.** Сценарий задаёт фильтр рёбер и переопределения ёмкости, а не правит граф.
5. **Ошибки на границе.** В ядре — `CoreException` с кодом; в UI — русский текст и подсказка.
6. **Один ответ — один модуль.** Вес ребра считается только в `CostModel`, обход — только в `Routing`,
   поток — только в `Flow`. Дублирование формулы запрещено.

## 3. Карта решения

```
routes-provider/
├─ WRoutes.sln
├─ src/
│  ├─ WRoutes.Core/                  # домен и алгоритмы, без IO
│  │   ├─ Units/                     # Meters, Seconds, Kph, VehiclesPerHour, GeoPoint
│  │   ├─ Domain/                    # RoadGraph, Node, Edge, RoadClass, EdgeFlags, EdgeId
│  │   ├─ Routing/                   # CostModel, Passability, Dijkstra, AStar, Yen, Route
│  │   ├─ Flow/                      # Dinic, MinCostFlow, FlowSolution, PathDecomposer
│  │   ├─ Convoy/                    # ConvoyTimeline, Bottleneck, оценка прохождения
│  │   ├─ Geo/                       # Haversine, азимут, GeoJSON-сериализация
│  │   ├─ Scenarios/                 # Scenario, ScenarioValidator, BlockReason
│  │   └─ CoreException.cs
│  ├─ WRoutes.Data/                  # импорт и хранение
│  │   ├─ Osm/                       # OsmPbfReader (+ Pbf/ProtoReader), TagMapping, RoadDefaults, GraphBuilder
│  │   └─ Storage/                   # GraphStore: версия формата, сжатие, загрузка/сохранение
│  ├─ WRoutes.App/                   # WPF (net8.0-windows)
│  │   ├─ App.xaml
│  │   ├─ Views/                     # MainWindow, панели (машина, сценарий, результаты)
│  │   ├─ ViewModels/                # MainViewModel, VehicleViewModel, ResultsViewModel
│  │   ├─ Services/                  # MapService, ScenarioStore, ExportService, RegionService
│  │   └─ Controls/                  # MapControl-обёртка, таймлайн колонны
│  ├─ WRoutes.Import/                # консоль: pbf → graph.bin + статистика
│  └─ legacy/ (вне sln)              # см. legacy/rust-spike
├─ tests/
│  └─ WRoutes.Core.Checks/           # консольные проверки: алгоритмы на синтетических графах
├─ assets/                           # region.mbtiles, graph.bin (в git не входят)
└─ docs/
```

## 4. WRoutes.Core

### Units

```csharp
public readonly record struct Meters(double Value)
{
    public static Meters Create(double value) => value switch
    {
        < 0 or double.NaN or double.PositiveInfinity => throw new CoreException(...),
        _ => new Meters(value),
    };
}
public readonly record struct GeoPoint(double Lat, double Lon);
```

Тесты: отказ на `NaN`, на отрицательную длину, на координаты вне диапазона.

### Domain

```csharp
public readonly record struct EdgeId(int Value);
public readonly record struct NodeId(int Value);

public sealed class RoadGraph
{
    // CSR: массивы вместо объектов — узлы и рёбра лежат подряд
    public ReadOnlySpan<int> EdgeTargets { get; }
    public Edge Edge(int edgeIndex);          // доступ по индексу
    public int NodeCount { get; } public int EdgeCount { get; }
}

public readonly record struct Edge(
    NodeId From, NodeId To, Meters Length, Kph SpeedLimit, byte Lanes,
    VehiclesPerHour Capacity, Meters? MaxHeight, double? MaxWeight,
    RoadClass Class, EdgeFlags Flags, int GeometryOffset, int GeometryCount);
```

`RoadGraph` строится билдером из `WRoutes.Data` и после `Build()` только читается.
Геометрия — отдельные массивы `double[] lats, lons`, рёбра ссылаются диапазоном.

Тесты: обратные рёбра, изоляция индексов, пустой граф.

### Routing

```csharp
public sealed class CostModel
{
    public Kph VehicleSpeed { get; init; } = Kph.Create(60);
    public Seconds SignalDelay { get; init; } = Seconds.Create(15);
    public Seconds TurnStraight { get; init; } = Seconds.Create(0);
    public Seconds TurnRight { get; init; } = Seconds.Create(3);
    public Seconds TurnLeft { get; init; } = Seconds.Create(10);
    public Seconds TurnUturn { get; init; } = Seconds.Create(25);
    public Seconds EdgeTime(Edge edge, double load);
    public Seconds TurnTime(Edge from, Edge to);
}

public static class PathFinder
{
    public static Route Shortest(RoadGraph graph, Scenario scenario, CostModel cost);
    public static IReadOnlyList<Route> Alternatives(RoadGraph graph, Scenario scenario, CostModel cost, int k);
}
```

Dijkstra — на `PriorityQueue<int, double>` с ленивым удалением (уменьшения ключа в .NET нет).
A\* — эвристика «расстояние по Haversine / максимальная возможная скорость» (максимум из
скорости машины и скоростей рёбер), допустима, потому что время не меньше этого значения.
Yen — k-кратчайшие по времени.

На графах больше 200 000 рёбер точный Yen заменяется штрафным поиском `AlternativesByPenalty`:
рёбра найденных маршрутов штрафуются (×3, при совпадении маршрута штраф ×10), нужно K Дейкстр
вместо O(K·N); время маршрутов пересчитывается по реальным весам. На Сибири (4,2 млн рёбер)
три альтернативы считаются примерно за 1 с.

Тесты: линия из пяти рёбер; перекрытие короткого маршрута; A\* = Dijkstra на детерминированном
графе; k=3 без дублей; время альтернатив сверяется с независимым расчётом стоимости маршрута.

### Passability

```csharp
public readonly record struct BlockReason(BlockKind Kind, string Text);
public enum BlockKind { None, Destroyed, HeightLimit, WeightLimit, AccessDenied }

public sealed class Passability
{
    public bool IsBlocked(Edge edge, out BlockReason reason);
    public VehiclesPerHour Capacity(Edge edge);
}
```

Высота — с запасом 0.3 м; отсутствие `maxheight` в OSM означает отсутствие ограничения
(пометки «не подтверждено» в модели нет).

### Flow

```csharp
public sealed class FlowSolution
{
    public VehiclesPerHour Value { get; }        // сколько доходит до цели
    public Seconds AverageTime { get; }          // среднее время машины в потоке
    public Seconds TotalCost { get; }            // поток × время по участкам
    public IReadOnlyDictionary<EdgeId, VehiclesPerHour> PerEdge { get; }
    public IReadOnlyList<FlowPath> Paths { get; } // разложение потока на маршруты
    public bool DemandSatisfied { get; }
}

public static class FlowSolver
{
    public static FlowSolution MaxFlow(g, scenario, cost, source, sink);
    public static FlowSolution MinCostMaxFlow(g, scenario, cost, source, sink);
    public static FlowSolution MinCostFlow(g, scenario, cost, source, sink, int demand);
}
```

Сеть — по дорожным рёбрам: вершины это перекрёстки, дуги — участки, ёмкость в авт/ч (целые),
стоимость — время проезда. Dinic даёт максимальный поток, SSP с потенциалами — тот же поток
минимальной стоимости.

**Повороты в потоке не учитываются.** Учёт штрафа за поворот требует состояния «дуга», и сеть
выросла бы на порядок; для оценки пропускной способности это приемлемое упрощение, и оно
зафиксировано здесь явно.

`MinCostFlow` с заданным спросом — ответ на исходную задачу: Dinic максимизирует «сколько влезет»
и может залить поток в длинный объезд, а МСФ при том же спросе выбирает короткий маршрут.
Контрпример в проверках: короткий путь 500 авт/ч и объезд 1000 авт/ч; спрос 300 — МСФ идёт
только по короткому (12 с на машину), Dinic заполняет оба и даёт среднее 804 с.

### Convoy

```csharp
public sealed class ConvoyTimeline
{
    public Seconds Arrival { get; }   // когда приедет последняя машина
    public Seconds Travel { get; }    // чистое время в пути
    public Seconds Waiting { get; }   // растяжение сверх собственного интервала
    public IReadOnlyList<ConvoyLeg> Legs { get; }
    public Bottleneck? Bottleneck { get; }
}

public static class ConvoyEstimator
{
    public static ConvoyTimeline Estimate(RoadGraph graph, Route route, Scenario scenario, CostModel cost);
}
```

Модель: интервал между машинами на участке — `max(headway, 3600 / ёмкость)`. Самое узкое место
задаёт интервал для всей колонны, поэтому `Arrival = Travel + (N − 1) × Spacing`, а
`Waiting = (N − 1) × (Spacing − headway)`. Это консервативная оценка: колонна, растянутая
узким местом, обратно не сжимается. Ёмкость 0 трактуется как 1 авт/ч, чтобы не делить на ноль.

### Geo

Хаверсинус, азимут (для штрафа за поворот), GeoJSON маршрута. Своими руками, без внешней
библиотеки: две формулы, которые тестируются один раз.

## 5. WRoutes.Data

### Данные для РФ

Регион — Российская Федерация. Полный экстракт `russia-latest.osm.pbf` — несколько гигабайт,
поэтому работаем нарезкой:

1. федеральный округ (для Красноярска — Сибирский) как базовый экстракт;
2. рабочая область — bbox вокруг города (`osmium extract -b` или районный экстракт Geofabrik).

Читатель работает в два прохода: первый собирает дороги и идентификаторы нужных узлов,
второй читает координаты только этих узлов. Это снизило пиковую память на Сибирском округе
с 13,5 ГБ (один проход) до примерно 6 ГБ и уложило импорт в 4 минуты.

Граф Сибирского федерального округа: 943 250 дорог, 1 628 073 узла, 4 195 944 ребра,
756 058 км, 20 401 светофор на участках, 849 рёбер с ограничением высоты. После оптимизации
файл графа — 109 МБ (было 1035 МБ), загрузка — 3,3 с (было 15,4 с), импорт — 40 с (было 239 с).

### Osm

- `OsmPbfReader` — собственный минимальный декодер OSM PBF: блоки, zlib, dense nodes, пути.
  Внешних библиотек нет; `ProtoReader` читает protobuf wire-формат (varint, zigzag, length-delimited).
  Ссылки путей дельта-кодированы — разворачиваются в абсолютные идентификаторы.
- `TagMapping` — теги → `RoadClass`, `maxheight` (`3.5`, `3.5 m`, `default`), `maxspeed` (включая
  `RU:urban`), `lanes`, `oneway`, `tunnel`, `bridge`.
- `RoadDefaults` — ёмкость и скорость по классу (motorway 2200 авт/ч на полосу, primary 1800,
  residential 900, track 200); отсутствующая высота — `null` плюс предупреждение в статистику.
- `GraphBuilder` — разрезание путей в узлах пересечений, накопление длины, двунаправленные рёбра,
  подсчёт светофоров (`highway=traffic_signals`).

### Storage

`GraphStore.Save/ Load` — заголовок `MAGIC + VERSION`, затем Brotli. Формат версии 5 колоночный:
координаты квантованы до 1e-6°, атрибуты ребра лежат по колонкам, геометрия — первая точка
абсолютная, дальше дельты в zigzag-varint. На Сибирском округе это 109 МБ вместо 1035 МБ и
3,3 с загрузки вместо 15,4 с. Геометрия упрощается алгоритмом Дугласа–Пекера (допуск 3 м).
При несовпадении версии — ошибка с просьбой пересобрать граф, а не тихое чтение мусора.

`ScenarioStore` — JSON-сценарий (версия 1): машина, колонна, загруженность, перекрытия,
переопределения ёмкости, точки А/Б и имя файла графа. При загрузке чужой версии — отказ;
если сценарий собран для другого графа, интерфейс предупреждает о возможном несовпадении
номеров участков.

`Exporter` — GeoJSON маршрута (линия WGS84 плюс свойства рейса: километры, минуты, габариты,
состав колонны) и CSV: варианты маршрута и загруженность участков потоком.

## 6. WRoutes.App (WPF)

- `MainWindow` — боковая панель WPF (инструменты, машина, результат, варианты, потоки) и карта
  `NativeMapView` (HwndHost с дочерним Win32-окном MapLibre Native).
- `MapHost/NativeMapController` — жизненный цикл карты: `RuntimeHandle`/`MapHandle`, Vulkan/D3D12/OpenGL,
  привязка к окну (`AttachTargetAsync`), кадры по требованию, `GestureRecognizer`, камера.
- `MapHost/NativeMapView` — ввод (мышь, колесо, касания, клавиши), определение короткого клика.
- Слои WRoutes — GeoJSON-источники `wr-route`, `wr-blocked`, `wr-capacity`, `wr-flow`,
  `wr-bottleneck`, `wr-markers` и line/circle-слои, создаются после `MapStyleLoaded`; данные
  обновляются `SetGeoJsonSourceDataAsync`. GeoJSON собирает `WRoutes.Core.Geo.GeoJsonBuilder`.
- Стиль карты — `map/style.template.json` (OpenFreeMap liberty) с подстановкой абсолютных
  `file://`-путей к `tiles/`, `glyphs/`, `sprites/`; fallback — онлайн-стиль (`WR_MAP_STYLE`).
- Клик: `LatLngsForPixels` → `GeoPoint` → `PathFinder.NearestNode` / ближайшее ребро; срез графа —
  по `LatLngBoundsForCameraAsync`.
- Стиль и слои передаются через `NativeMapController`; граф и расчёты остаются в `WRoutes.Core`.
## 7. WRoutes.Import

`dotnet run --project src/WRoutes.Import -- --pbf region.osm.pbf --out assets/graph.bin`

Печатает: число узлов и рёбер, доля рёбер с `maxheight`, распределение по классам, время сборки.
Этот вывод — первый тест качества данных региона.

## 8. Зависимости (NuGet)

| Пакет | Зачем | Когда |
|---|---|---|
| — (свой декодер) | чтение `.osm.pbf` | итерация 1, сделано |
| `Maplibre.NativeFfi` (вендорен) + `maplibre-native-c.dll` | карта: векторные тайлы, подписи, стили | итерация 8 |
| OpenFreeMap (стиль liberty, данные OSM/OpenMapTiles) | офлайн-набор карты | итерация 8 |
| — (без пакетов) | проверки: свой раннер в `tests/WRoutes.Core.Checks` | итерация 2 |
| `BenchmarkDotNet` | замеры маршрута и потока | итерация 5+ |
| `MessagePack` | бинарный кэш графа | если JSON окажется медленным |

Версии сверить при установке: `dotnet add package ... ` фиксирует актуальную стабильную.

## 9. Отличия от Rust-версии

| Аспект | Rust | C# |
|---|---|---|
| Граф | `Vec` + индексы, без `petgraph` | CSR-массивы, структура `Edge` |
| Очередь приоритетов | `BinaryHeap` с уменьшением ключа | `PriorityQueue` + ленивое удаление |
| Хранение графа | rkyv | Brotli + JSON (MessagePack — по замеру) |
| Карта | MapLibre + PMTiles (JS) | MapLibre Native + maplibre-native-ffi (C#, офлайн-тайлы) |
| UI | Tauri / egui | WPF + XAML |
| Сборка | cargo | dotnet build/publish |
| Тесты | `#[test]` | консольные проверки (свой раннер, без пакетов) |

## 10. Итерации и проверки

| Итерация | Содержание | Проверка | Дни |
|---|---|---|---|
| 0 | solution, проекты, пустое окно WPF | `dotnet build` и окно | 0,5 |
| 1 | импорт OSM, граф, `graph.bin`, статистика | граф из фикстуры + реальный регион | 2–3 |
| 2 | Units, Domain, Cost, Passability, Dijkstra, A\*, Yen | 15+ тестов ядра | 3 |
| 3 | WPF + карта (тогда Mapsui; с итерации 8 — MapLibre Native): A→B, панель машины | маршрут на карте, высота меняет путь | 3–4 |
| 4 | колонна: таймлайн и узкие места | 18 машин, ёмкость 600 | 1,5–2 |
| 5 | Dinic + МСМФ + разложение | контрпример max-flow / МСМФ | 3–4 |
| 6 | сценарии, GeoJSON/CSV | перезапуск восстанавливает сценарий | 2 |
| 7 | публикация, офлайн-ассеты | `dotnet publish -r win-x64` без сети | 1,5–2 |

Итого MVP: **16–19 рабочих дней** (на 1–3 дня меньше Rust-оценки: UI без JS и npm, OSM-парсер
готовый, но добавится время на NuGet и XAML).

## 11. Риски

| Риск | Что делаем |
|---|---|
| .NET 7 был вне поддержки | решено: проект на .NET 10, SDK 10.0.405 локально в `.tools\dotnet10` |
| NuGet требует сети, песочница её не пропускает | restore один раз с полным доступом, пакеты кэшируются в `.nuget` проекта; `api.nuget.org` в этой сети недоступен — источник переключён на v2-фид |
| `dotnet test` выбирает x86-хост, а установлена только x64-среда | проверки вынесены в консольный раннер; xUnit вернём, когда будет полный SDK |
| Пустые `maxheight` в OSM | ограничение применяется только при наличии тега; иначе проезд разрешён |
| Ёмкости дорог не в OSM | формула по классу, полосам и светофорам, коэффициенты видны в интерфейсе |
| Офлайн-карта | векторные тайлы OpenFreeMap скачиваются один раз скриптом `tools/fetch_vector_map.py` |
| МСМФ медленно на большом графе | квантование ёмкостей, субграф по bbox, замер через BenchmarkDotNet |

## 12. Открытые решения

1. **Регион** — определяет размер PBF и набора векторных тайлов.
2. **.NET 8/7** — решено: проект на .NET 10 (требование `Maplibre.NativeFfi`), SDK локально в `.tools\dotnet10`.
3. **Карта** — решено: официальный `maplibre-native-ffi` (MapLibre Native) в WPF; ядро и данные не зависят от движка карты.
