# Архитектура и модульная декомпозиция

Приложение для организации жизнеобеспечения населения в безопасном районе: маршрутизация
с ограничениями (высота, разрушения, светофоры, повороты), оценка пропускной способности
и время прохождения колонны. Десктоп, без бэкенда и без сети в рантайме.

Статус: проект плана. Код ещё не начат; документ фиксирует границы модулей до первой строки.

## 1. Границы

**Входит:**

- офлайн-граф дорог региона из OSM (сборка отдельной CLI-утилитой, не в рантайме);
- маршрут «одна машина / одна колонна» по времени с учётом высоты, веса, разрушений,
  светофоров и поворотов;
- k-кратчайшие альтернативы (что делать, если мост разрушен);
- максимальная пропускная способность и распределение потока минимальной стоимости;
- время прохождения и узкие места для колонны из N машин;
- сценарии (что разрушено, где перекрыто) с сохранением в файл;
- экспорт результата (GeoJSON маршрута, CSV таблицы).

**Не входит (первая версия):**

- трафик в реальном времени и time-dependent маршрутизация;
- запреты поворотов из OSM-relations;
- мультикоммодитный поток и оптимизация распределения населения по нескольким убежищам;
- редактирование графа внутри приложения (только перекрытия и переопределения ёмкости);
- мобильные платформы, сервер, синхронизация.

## 2. Правила, которые держат модули

1. **Направление зависимостей только вниз:** `ui → rp-app → rp-core`; `rp-osm → rp-core`.
   Обратных рёбер нет, циклов нет.
2. **`rp-core` без IO.** Ни файлов, ни сети, ни времени, ни Tauri. Только чистые функции над
   структурами. Всё, что требует диска, — в `rp-app` или `rp-osm`.
3. **Единицы — в типах.** `Meters`, `Seconds`, `MetersPerSecond`, `VehiclesPerHour`,
   `Meters` для габаритов. Никаких «просто f64» через границы модулей.
4. **Граф неизменяем после загрузки.** Сценарий не копирует граф и не правит его; он задаёт
   фильтр рёбер и переопределения ёмкости, которые применяются при запросе.
5. **Ошибки на границе.** Внутри ядра — `CoreError` (thiserror), в `rp-app` — маппинг
   в `CommandError` с человеческим русским текстом, в UI — только текст.
6. **Один ответ — один модуль.** Dijkstra живёт только в `route`, поток — только в `flow`,
   вес ребра считается только в `cost`. Дублирование формулы запрещено.

## 3. Карта

```
routes-provider/
├─ Cargo.toml                     # workspace: resolver 2, общие версии зависимостей
├─ rust-toolchain.toml            # пин stable
├─ .tools/                        # локальный Rust и кэши (в git не входит)
├─ crates/
│  ├─ core/                       # rp-core — домен и алгоритмы, без IO
│  │   └─ src/
│  │       ├─ lib.rs              # реэкспорты, prelude
│  │       ├─ units.rs            # newtype-единицы, Coords
│  │       ├─ model/
│  │       │   ├─ mod.rs          # Node, Edge, RoadGraph, EdgeId, NodeId
│  │       │   ├─ vehicle.rs      # Vehicle, Convoy
│  │       │   └─ scenario.rs     # Scenario, Blocked/Overrides, валидация
│  │       ├─ cost.rs             # CostModel, TurnModel, вес ребра
│  │       ├─ constraints.rs      # проходимость ребра под сценарий
│  │       ├─ route.rs            # Dijkstra, A*, Yen
│  │       ├─ flow.rs             # Dinic, min-cost flow, разложение на пути
│  │       ├─ convoy.rs           # таймлайн колонны, узкие места
│  │       ├─ geo.rs              # расстояние, азимут, GeoJSON
│  │       └─ error.rs            # CoreError
│  ├─ osm/                        # rp-osm — сборка графа из .osm.pbf (bin)
│  │   └─ src/
│  │       ├─ main.rs             # clap-интерфейс
│  │       ├─ pbf.rs              # потоковое чтение узлов/путей
│  │       ├─ tags.rs             # разбор тегов, классы дорог
│  │       ├─ defaults.rs         # дефолты ёмкостей/высот по классу
│  │       ├─ build.rs            # сборка графа: разрезание, длины, смежность
│  │       └─ serialize.rs        # rkyv: запись/чтение с версией и контрольной суммой
│  └─ app/                        # rp-app — оболочка (Tauri 2)
│      └─ src/
│          ├─ main.rs             # точка входа
│          ├─ state.rs            # AppState: граф, сценарий, мета региона
│          ├─ paths.rs            # каталоги данных, поиск ассетов
│          ├─ dto.rs              # serde-DTO для IPC
│          ├─ error.rs            # CommandError
│          └─ commands/
│              ├─ mod.rs
│              ├─ region.rs       # load_region, stats
│              ├─ routing.rs      # plan_route, alternatives
│              ├─ flow.rs         # plan_flow
│              ├─ convoy.rs       # plan_convoy
│              ├─ scenario.rs     # save/load/reset
│              └─ export.rs       # GeoJSON, CSV
├─ ui/                            # если план A (Tauri)
│   └─ src/
│       ├─ main.ts
│       ├─ api.ts                 # типизированные invoke
│       ├─ store.ts               # состояние интерфейса
│       ├─ format.ts              # км, минуты, авт/ч, склонения
│       ├─ map/
│       │   ├─ map.ts             # MapLibre + PMTiles
│       │   ├─ layers.ts          # слои: маршрут, альтернативы, перекрытия
│       │   └─ interaction.ts     # выбор точек, клик по дороге = разрушить
│       └─ panels/
│           ├─ vehicle.ts         # габариты и колонна
│           ├─ scenario.ts        # перекрытия и ёмкости
│           └─ results.ts         # маршрут, таймлайн, узкие места
└─ assets/                        # region.pmtiles, graph.rkyv (или %APPDATA%)
```

Если план B (чистый Rust), `crates/app` заменяется на `crates/gui` с модулями
`app.rs`, `views/`, `paint/`; всё, что ниже `rp-core`, не меняется.

## 4. rp-core: модули

### 4.1 `units.rs`

Ответственность: единицы и координаты, чтобы «метры» не встретились с «секундами».

```rust
pub struct Meters(pub f64);
pub struct Seconds(pub f64);
pub struct Kph(pub f64);
pub struct VehiclesPerHour(pub u32);
pub struct Coords { pub lat: f64, pub lon: f64 }
```

Инвариант: конструкторы не пропускают `NaN`, отрицательную длину и координаты вне диапазона.
Тесты: 4 конструктора, по одному на отказ.

### 4.2 `model/`

Ответственность: домен. Никакой логики маршрутизации.

```rust
pub struct RoadGraph { /* узлы, рёбра, индекс смежности */ }

pub struct Node { pub id: NodeId, pub pos: Coords, pub signals: u8 }
pub struct Edge {
    pub id: EdgeId, pub from: NodeId, pub to: NodeId,
    pub length: Meters, pub speed_limit: Kph, pub lanes: u8,
    pub capacity: VehiclesPerHour,      // базовая, из дефолтов класса
    pub max_height: Option<Meters>, pub max_weight: Option<f64>,
    pub class: RoadClass, pub flags: EdgeFlags, // tunnel/bridge/oneway/dirt
    pub geometry: Vec<Coords>,
}
```

Ключевое решение: `RoadGraph` неизменяем, сценарий — отдельная структура.

```rust
pub struct Scenario {
    pub vehicle: Vehicle,
    pub blocked: HashSet<EdgeId>,
    pub capacity: HashMap<EdgeId, VehiclesPerHour>, // переопределения
    pub load: HashMap<RoadClass, f64>,             // 0..1, загруженность
    pub origin: Coords, pub target: Coords,
}
```

Инварианты: `blocked` не пересекается с переопределениями (перекрытие сильнее); `load ∈ [0,1]`;
`Vehicle` валиден (высота > 0, count > 0, headway ≥ 0). `Scenario::validate() -> Result<(), CoreError>`.

Тесты: сериализация в JSON и обратно, валидация на 6 некорректных сценариях.

### 4.3 `cost.rs`

Ответственность: единственная формула веса.

```rust
pub struct CostModel {
    pub v_vehicle: Kph,
    pub signal_delay: Seconds,       // на один светофор
    pub turn: TurnPenalties,         // straight/right/left/u_turn
}
impl CostModel {
    pub fn edge_time(&self, edge: &Edge, load: f64) -> Seconds;
    pub fn turn_time(&self, from: &Edge, to: &Edge) -> Seconds; // по азимутам
}
```

`edge_time = length / effective_speed + signal + turn`, где
`effective_speed = min(speed_limit, v_vehicle) * (1 - 0.6*load)`. Коэффициент 0.6 — допущение,
вынесено в конфиг и подписано в UI.

Тесты: светофор +10 с; поворот налево +10 с; загруженность 0.5 замедляет вдвое; нулевая загрузка
даёт ровно `length / speed`.

### 4.4 `constraints.rs`

Ответственность: проходимость ребра под сценарий. Один предикат, один смысл.

```rust
pub struct Passability<'a> { scenario: &'a Scenario }
impl Passability<'_> {
    pub fn edge(&self, edge: &Edge) -> Result<(), BlockReason>;
    pub fn capacity(&self, edge: &Edge) -> VehiclesPerHour;
}
```

`BlockReason`: `Destroyed`, `HeightLimit`, `WeightLimit`, `AccessDenied`, `TooNarrow`.
Высота сравнивается с запасом 0.3 м и флагом «данные из OSM не подтверждены».

Тесты (синтетический граф): мост 3.2 м при машине 3.4 м → `HeightLimit`; разрушенное ребро;
переопределение ёмкости; ребро без `max_height` проходит с пометкой «не подтверждено».

### 4.5 `route.rs`

```rust
pub struct Route { pub edges: Vec<EdgeId>, pub time: Seconds, pub distance: Meters,
                   pub legs: Vec<Leg> }  // Leg: ребро + время + причина задержки

pub fn shortest_path(graph: &RoadGraph, scenario: &Scenario, cost: &CostModel) -> Result<Route, CoreError>;
pub fn alternatives(graph: &RoadGraph, scenario: &Scenario, cost: &CostModel, k: usize) -> Vec<Route>;
```

Внутри: Dijkstra по `CostModel`, A* с эвристикой `haversine / v_vehicle`, Yen для альтернатив.
Эвристика допустима, потому что время не может быть меньше расстояния делить на максимальную скорость.

Тесты: линия из 5 рёбер; два маршрута, где короткий перекрыт; A* = Dijkstra по времени на 100
случайных графах; k=3 даёт 3 различных маршрута без повторов.

### 4.6 `flow.rs`

Ответственность: пропускная способность и распределение.

```rust
pub struct FlowSolution {
    pub value: VehiclesPerHour,   // суммарный поток в цель
    pub cost: Seconds,            // суммарное время потока
    pub per_edge: HashMap<EdgeId, VehiclesPerHour>,
    pub paths: Vec<FlowPath>,     // разложение потока на маршруты
}
pub fn max_flow(graph, scenario, capacity: &Passability) -> FlowSolution;
pub fn min_cost_flow(graph, scenario, cost, capacity) -> FlowSolution;
```

Ёмкость приводится к целым единицам (100 авт/ч), чтобы Dinic и SSP работали с `u64`.
Разложение потока — после решения: пока есть положительный поток, вычитать путь Дейкстрой.

Тесты: контрпример «max-flow выбирает вдвое длиннее»; поток сохранён (сумма входов = выходов);
`value` МСМФ = `value` Dinic; `cost` МСМФ ≤ `cost` любого другого решения той же величины.

### 4.7 `convoy.rs`

```rust
pub struct ConvoyTimeline {
    pub arrival: Seconds, pub legs: Vec<ConvoyLeg>,
    pub bottleneck: Option<Bottleneck>,
}
pub struct Bottleneck { pub edge: EdgeId, pub capacity: VehiclesPerHour, pub clearance: Seconds }
pub fn estimate(route: &Route, vehicle: &Vehicle, cost: &CostModel) -> ConvoyTimeline;
```

Формула: `arrival = Σ edge_time + (count − 1) · headway + Σ очередь`,
очередь на ребре = `max(0, count / capacity − проезд)`. Узкое место — минимум ёмкости по маршруту.

Тесты: 18 машин, ёмкость 600 → узкое место и время очистки; одна машина = время маршрута;
headway 0 не даёт деления на ноль.

### 4.8 `geo.rs`

Расстояние по хаверсинусу, азимут между координатами (для поворотов), GeoJSON-сериализация
маршрута и точек. Тесты: Москва–Петербург ≈ 635 км ± 1%; азимут 0/90/180.

### 4.9 `error.rs`

```rust
pub enum CoreError { NoGraph, NoPath { from: Coords, to: Coords }, InvalidScenario(String), ... }
```

## 5. rp-osm

- `pbf.rs`: два прохода — индексируем координаты узлов, затем читаем way с тегом `highway`.
- `tags.rs`: таблица соответствия тегов → `RoadClass`, `max_height` (форматы `3.5`, `3.5 m`,
  `default`), `maxspeed` (в т.ч. `RU:urban`), `lanes`, `oneway`, `tunnel`, `bridge`.
- `defaults.rs`: ёмкость и скорость по классу (motorway 2200 авт/ч на полосу, primary 1800,
  residential 900, track 200); отсутствующая высота — `None` + предупреждение в статистику.
- `build.rs`: разрезание way в узлах пересечений и на концах геометрии, накопление длины,
  построение двунаправленных рёбер, подсчёт светофоров у узла (`highway=traffic_signals`).
- `serialize.rs`: `MAGIC + VERSION` заголовок, rkyv-пейлоад, CRC32; несовпадение версии — ошибка
  с просьбой пересобрать граф, а не тихое чтение мусора.
- CLI: `rp-build-graph --pbf region.osm.pbf --out graph.rkyv --stats`.

Тесты: мини-PBF фикстура (3 узла, 2 way); way с `highway=footway` отбрасывается; `maxheight=3.2`
попадает в ребро; повторная запись/чтение даёт идентичный граф.

## 6. rp-app

```rust
pub struct AppState { graph: RwLock<Option<Arc<RoadGraph>>>, scenario: RwLock<Scenario>, meta: RwLock<RegionMeta> }
```

Команды — тонкие: валидация DTO → вызов ядра → DTO результата. Никаких алгоритмов в командах.

| Команда | Вход | Выход |
|---|---|---|
| `load_region` | `{ id }` | `RegionMeta` (число узлов/рёбер, bbox, доля высот) |
| `plan_route` | `{ vehicle, origin, target, blocked, overrides }` | `RouteDto` (GeoJSON + ноги + время) |
| `alternatives` | то же + `k` | `RouteDto[]` |
| `plan_flow` | `{ scenario }` | `FlowDto` (поток, пути, загрузка рёбер) |
| `plan_convoy` | `{ vehicle, route_edges }` | `TimelineDto` (прибытие, узкие места) |
| `save_scenario` / `load_scenario` | путь + JSON | подтверждение |
| `export_route` | маршрут + формат | путь к файлу |

Правила: DTO в camelCase, координаты `[lon, lat]` (как в GeoJSON), время в секундах,
в UI переводится в минуты. Ошибки — `{ code, message, hint }`.

Тесты: команда на пустом состоянии возвращает понятную ошибку, а не панику; загрузка графа
дважды не течёт; DTO ⇄ домен не теряет поля (round-trip).

## 7. ui/

- `api.ts` — единственное место, где вызывается `invoke`; типы DTO импортируются из `bindings.ts`,
  сгенерированного вручную (пока нет specta — руками, но в одном файле).
- `map.ts` — MapLibre + протокол PMTiles, атрибуция ODbL обязательна.
- `interaction.ts` — режимы: «точка A», «точка B», «разрушить дорогу», «переопределить ёмкость».
  Клик по дороге ищет ближайшее ребро в радиусе 30 м экранного пространства.
- `panels/*` — форма без «сохранения»: каждое изменение параметра пересчитывает результат
  (debounce 250 мс).
- Пустое состояние: «загрузите регион» вместо пустой карты.

Тесты: `format.ts` (единицы, склонения) — vitest; остальное — ручная проверка по чек-листу.

## 8. Данные между модулями

```
PBF ──rp-osm──▶ graph.rkyv ──load_region──▶ AppState.graph (Arc, immutable)
                                                   │
Scenario (JSON) ──────────────────────────────────▶│
                                                   ▼
                    constraints ─▶ route ─▶ convoy ─▶ DTO ─▶ map
                                    └────▶ flow ────┘
```

`Scenario` — единственный изменяемый объект пользователя. Всё остальное — производные значения.

## 9. Соответствие итерациям

| Итерация | Модули | Проверка |
|---|---|---|
| 0 | каркас workspace, `.tools`, `crates/app` с пустым окном | `cargo build` проходит, окно открывается |
| 1 | `rp-osm` целиком, `units`, `model` | граф из фикстуры; статистика по региону |
| 2 | `cost`, `route`, `constraints`, `geo` | 12 тестов ядра, маршрут на карте |
| 3 | `app/commands/routing`, `ui/map`, `ui/panels/vehicle` | клик A→B рисует маршрут; высота меняет путь |
| 4 | `convoy`, `ui/panels/results` | таймлайн и узкое место в UI |
| 5 | `flow` | контрпример max-flow против МСМФ в тестах и в отчёте |
| 6 | `scenario`, `export` | сохранение/загрузка, GeoJSON/CSV |
| 7 | упаковка | инсталлятор, запуск без сети |

## 10. Открытые решения

1. **UI: Tauri + MapLibre или чистый egui.** Влияет только на `crates/app` и `ui/`, ядро
   не меняется. Пока заложен Tauri.
2. **Регион.** Определяет размер `.osm.pbf`, дизайн тайлов и пределы графа.
3. **Источник подложки.** PMTiles (офлайн, рекомендуем) против онлайн-тайлов OSM.
