# MapLibre Native (вариант 1А): план и результаты спайка

Решение: карту переводим на **официальный `maplibre-native-ffi`** — C-API MapLibre
Native с .NET-биндингом и своим WPF-хостом (вариант 1А). Ядро и данные
(`WRoutes.Core`, `WRoutes.Data`, проверки) остаются на C# без изменений.

## Что уже проверено (спайк 18.12.2026)

- .NET-биндинг и WPF-пример из репозитория `maplibre-native-ffi` собираются на
  **.NET 10** (биндинг и пример таргетят `net10.0` / `net10.0-windows`).
  SDK 10.0.405 поставлен локально в `.tools/dotnet10` (в систему не ставили).
- В релизе `v0.202612.5` есть готовый Windows x64-бинарник
  `maplibre-native-c-windows-x64.tar.gz` (30 МБ), собирать C++ не нужно. Внутри:
  `bin/maplibre-native-c.dll` (18,7 МБ), `bin/dxcompiler.dll` (21,2 МБ),
  `bin/vcruntime140.dll`, заголовки и `.lib`.
- Официальный пример `examples/wpf` собран и запущен: карта рисуется через
  **Vulkan** (в логе — NVIDIA GeForce RTX 3050), стиль `tiles.openfreemap.org/styles/liberty`
  загрузился по сети, видны подписи и 3D-здания. Скриншот — `.tools/tmp/ffi-example.png`.
- Реализация `maplibre-native-ffi` — это **mln-rs**, Rust-порт MapLibre Native
  (см. `AGENTS.md` репозитория FFI), статус — prerelease. Версия зафиксирована:
  `v0.202612.5`.

### Как устроен WPF-хост в примере

- `MapView` — `HwndHost` с дочерним Win32-окном; `MapController` вызывает
  `AttachTargetAsync(new RenderTarget.Win32Window(...))` и сам передаёт кадры
  (`RenderDriverKind.CoreWorker`, `RedrawWake`/`FrameWake`, `DemandFrame` по
  `CompositionTarget.Rendering`).
- Бэкенд выбирается библиотекой: Vulkan, затем D3D12, затем OpenGL.
- Ввод (мышь, колесо, касания, клавиши) читает `MapView` и передаёт в
  `GestureRecognizer`; кадры и инерция тикают по требованию.
- **Airspace**: поверх дочернего HWND WPF-элементы не рисуются. В примере статус
  вынесен в отдельное окно (`StatusOverlay`). В нашем UI слева панель WPF и карта
  в соседней ячейке — это не мешает; подсказки поверх карты придётся убрать или
  показывать в статус-строке/панели.

### Сборка примера в этой среде

- `dotnet build examples/wpf/MaplibreWpfExample.csproj` с `-p:SelfContained=false
  -p:RuntimeIdentifier= -p:IsTrimmable=false -p:IsAotCompatible=false
  -p:EnableTrimAnalyzer=false -p:EnableAotAnalyzer=false` (framework-dependent:
  runtime packs с v2-фида недоступны, а нативный код и так x64).
- Переменные: `DOTNET_ROOT=<repo>/.tools/dotnet10`, `TMP/TEMP=<repo>/.tools/tmp`
  (профильный Temp в этой среде закрыт), `NUGET_PACKAGES=<repo>/.nuget/packages`.
- `mln-rs` пишет кэш пайплайнов в `%LOCALAPPDATA%\mln-rs\...`; в этой среде
  запись недоступна (предупреждение в логе, на работу не влияет).

## План интеграции в WRoutes

1. **Поднять приложение до `net10.0-windows`** (или хотя бы `WRoutes.App`);
   `Core/Data/Import` можно оставить на `net7.0` — они совместимы. Проверить
   сборку решения .NET 10 SDK.
2. **Вендорить биндинг и нативную библиотеку**: `Maplibre.NativeFfi` (проект
   или собранный пакет) + `maplibre-native-c.dll`, `dxcompiler.dll`,
   `vcruntime140.dll` рядом с exe.
3. **Порт хоста** `MapView`/`MapController` из примера в `WRoutes.App` (или
   отдельный проект `WRoutes.MapHost`), с адаптацией под наш код: снять
   зависимость от `Mapsui`/`BruTile` в UI.
4. **Локальные векторные тайлы**: Protomaps-вырезка (PMTiles) для Сибирского
   округа/Красноярска; стиль, глифы (кириллица) и спрайты — локально. Проверить
   офлайн-чтение локальных источников в mln-rs (MBTiles/PMTiles/путь к файлу).
5. **Слои на GeoJSON**: маршрут, перекрытия, ёмкости, поток, маркеры А/Б,
   варианты — через `AddStyleSourceJsonAsync` / `AddStyleLayerJsonAsync` /
   `SetGeoJsonSourceDataAsync` (или удобные обёртки).
6. **События и камера**: клик → ближайший узел/ребро (наши `PathFinder`),
   `FitCameraAsync` к маршруту, `--center/--zoom`, `LatLngsForPixels` для
   попаданий, видимые границы — для среза области.
7. **Упаковка**: `publish.cmd` копирует нативные DLL и ресурсы карты (`style/`,
   `glyphs/`, `sprites/`, `tiles/`); проверить размер поставки и старт.
8. **Документация и проверки**: обновить SETUP/ARCHITECTURE, скриншоты;
   Core-проверки (57) не трогаем, добавить при необходимости проверки
   сериализации GeoJSON/стиля.

## Риски

- `mln-rs` и биндинг — prerelease; API может меняться между релизами.
- В этой среде недоступен `api.nuget.org` (v3) — self-contained publish с
  runtime packs может потребовать обходного пути (framework-dependent или
  локальный кэш).
- Нет XAML-оверлеев поверх карты (airspace).
- GPU: Vulkan проверен на RTX 3050; на машинах без Vulkan — D3D12/OpenGL,
  проверить на целевых ПК.
- Локальные тайлы и стиль: путь к ресурсам, глифы и спрайты надо проверить
  отдельно от онлайн-демо.

## Ход работ

### Этап 1 — каркас и основное окно (сделано 18.12.2026)

- Все проекты переведены на .NET 10 (`net10.0` / `net10.0-windows`); 57/57 проверок
  проходят на .NET 10. Нужен SDK 10: используется локальный `.tools/dotnet10`;
  restore в этой среде идёт из кэша пакетов (`--configfile` без источников).
- Биндинг `Maplibre.NativeFfi` вендорен в `vendor/Maplibre.NativeFfi` (BSD-2);
  нативные `maplibre-native-c.dll`, `dxcompiler.dll`, `vcruntime140.dll` берутся
  из `.tools/maplibre-native-c/maplibre-native-c-windows-x64/bin` (свойство
  `MaplibreNativeCInstallDir`, копируются в вывод и публикацию).
- Портированы `NativeMapView` (HwndHost, ввод в GestureRecognizer, определение
  короткого клика) и `NativeMapController` (Vulkan/D3D12/OpenGL, кадры по
  требованию, привязка к окну, клики → координаты через `LatLngsForPixels`).
- Слой наложений: источники и line/circle-слои `wr-route`, `wr-blocked`,
  `wr-capacity`, `wr-flow`, `wr-bottleneck`, `wr-markers` создаются после
  `MapStyleLoaded` (`AddStyleSourceJsonAsync`, `AddStyleLayerJsonAsync`), данные
  обновляются `SetGeoJsonSourceDataAsync`; `GeoJsonBuilder` собирает GeoJSON.
- Камера: `FitBounds` (FitCameraAsync), `SetView` (UpdateCamera), видимая область
  через `LatLngBoundsForCameraAsync` для среза графа.
- `MainWindow` переведён на нативную карту: Mapsui и BruTile убраны из проекта и
  зависимостей, меню «Подложка» (MBTiles) удалено, все слои собираются из
  геометрии графа. Стиль сейчас онлайн — OpenFreeMap liberty; переопределяется
  переменной `WR_MAP_STYLE`.
- Проверено: `WRoutes.App.exe <граф> --from 56.0100,92.8500 --to 56.0300,92.8900`
  — маршрут 4,5 км / 8,7 мин / 65 участков, синяя линия с белой обводкой и
  маркеры А/Б на нативной карте с подписями улиц по-русски.

![Основное окно на MapLibre Native](screenshots/maplibre-native-main.png)

### Этап 2 — офлайн-карта и доводка (сделано 18.12.2026)

- **Офлайн-набор**: `tools/fetch_vector_map.py` скачивает тайлы OpenFreeMap (PBF), глифы
  Noto Sans Regular/Bold/Italic (латиница, кириллица, пунктуация), спрайты и строит
  `style.template.json` (стиль liberty без растрового слоя Natural Earth, с плейсхолдерами).
  Красноярск: z0–14 — 968 тайлов; обзор СФО: z0–8 — 2508 тайлов (10 тайлов z8 не скачались,
  повторный запуск их не добирает — дыры на обзоре незаметны). Итого `assets/map` ~53 МБ,
  3514 файла; в git не входит (`assets/map/` в .gitignore), собирается скриптом.
- **Загрузка стиля**: `MapStyleLoader` подставляет абсолютные `file://`-URI в шаблон и отдаёт
  JSON в `JsonDocument.Text` (контроллер понимает и URL, и инлайн-JSON); `WR_MAP_STYLE` —
  переопределение. Без папки `map` — онлайн-фолбэк.
- **Проверено офлайн**: основное окно с графом Сибири и локальной картой рисует Красноярск
  с русскими подписями улиц; внешних URL в стиле только атрибуция. `--from/--to` — маршрут
  4,5 км / 8,7 мин; клики мышью в дочернее окно (PostMessage) ставят А и Б, считают маршрут
  (2,3 км / 3,2 мин), перекрытие и ёмкость меняют счётчики, «Сбросить правки» их обнуляет.
- **Сборка**: self-contained single-file exe 58,6 МБ + нативные DLL (maplibre 18,7 МБ,
  dxcompiler 21,2 МБ и др.) + `map\` (~53 МБ) = ~160 МБ без графа; runtime packs .NET 10
  (NetCore/WindowsDesktop/AspNetCore/Host win-x64 10.0.16) скачаны в `.tools/local-feed`,
  restore — с `--configfile` на него. `publish.cmd` переписан под .NET 10 и `map\`.
- **Проверки**: 60/60 (добавлены GeoJsonChecks: порядок [долгота, широта], коллекция,
  независимость от культуры); `GeoJsonBuilder` перенесён в `WRoutes.Core.Geo`.
- **Статус бар**: «Загрузка стиля…» сменяется на «Карта загружена.», если карта ещё не
  перекрыла статус другим сообщением.

### Что осталось

1. Причесать мелочи: `--native-probe` оставить как диагностику или убрать; проверить запуск
   на машине без Vulkan (D3D12/OpenGL); проверить поток («Пропускная способность») на срезе.
2. Финальные скриншоты и обновление README.

- **Тёмная тема**: 	ools/fetch_vector_map.py сохраняет и style.template.json (light, liberty), и style.dark.template.json (OpenFreeMap dark); чекбокс «Тёмная тема» в шапке вызывает NativeMapController.SetStyle, после MapStyleLoaded слои WRoutes пересоздаются и данные перерисовываются, камера не сбрасывается. Проверено: тёмный стиль, маршрут и маркеры на месте, скриншот docs/screenshots/maplibre-dark.png.

- **Москва**: к тайлам добавлен город (bbox 37.15..38.05, 55.50..56.00, z0-14) — 2418 тайлов (набор карты ~161 МБ); граф из BBBike Moscow.osm.pbf — 271 183 узла, 608 988 рёбер, 11,8 МБ; маршрут Кремль → Хамовники 5,7 км / 9,3 мин, 101 участок. Скриншот docs/screenshots/maplibre-moscow.png.

- **Перекрытие дороги целиком**: двусторонняя дорога — два направленных ребра; добавлен RoadGraph.ReverseEdge, перекрытие/ёмкость применяются к обоим направлениям (счётчики считают физические участки), старые сценарии нормализуются при загрузке; 2 новые проверки (62/62). Ёмкость: слой wr-capacity перенесён поверх маршрута (фиолетовый пунктир) и добавлен слой wr-capacity-labels с подписью «N авт/ч» по центру участка. Проверено кликами на Москве: перекрытие 1 физического участка, ёмкость 300 видна на маршруте; скриншот docs/screenshots/maplibre-block-capacity.png.

### Исправления по ревью (20.12.2026)

- **B1 светофоры**: `CountSignals` считает конечный узел для прямого ребра и начальный для обратного — сигнал на перекрёстке учитывается один раз (графы Москвы и Сибири переимпортированы).
- **B2 Yen**: устранён двойной учёт префикса и неверный штраф поворота; добавлена проверка совпадения времени альтернатив с расчётом стоимости.
- **B3 состояние**: `ResetResults`/`ClearFlowResult` сбрасывают маршрут/варианты/поток при загрузке графа и сценария, сбросе правок, изменении точек, параметров машины, загрузки, перекрытий и ёмкостей; выбранная альтернатива становится `_lastRoute`.
- **B4 сценарий**: `ScenarioState.Validate` (диапазоны узлов/рёбер, неотрицательные ёмкости) до применения; при другом имени графа — подтверждение; 5 новых проверок.
- **B5 экспорт потока**: `Exporter.FlowToCsv(graph, solution, scenario)` пишет эффективную ёмкость с учётом переопределений.
- **B6/B7 клики**: статус первого клика — «Точка А»; второй клик двойного щелчка не ставит точку (проверено PostMessage: после двойного клика остаётся только точка А).
- **B8 масса**: `Vehicle` отклоняет NaN/Infinity (`ErrorCode.NotFinite`), `Parse` — тоже.
- **B9 глифы**: добавлен диапазон 4096–4351 (проверено — ошибок загрузки глифов в stderr нет).
- **B11 чистый клон**: добавлен `tools/fetch_native.py`, проверка наличия `maplibre-native-c.dll` при сборке, предупреждение об отсутствии `assets\map`, инструкция в SETUP.
- **B12/B10**: выбранная альтернатива обновляет `_lastRoute`; документация приведена к коду.

Итог: **67/67 проверок**, сборка без предупреждений; дистрибутив пересобран.

### Повторное ревью (20.12.2026)

- B1–B12 подтверждены исправленными; новое: **B13** выбор альтернативы теперь пересчитывает колонну и узкое место (ShowConvoy в OnAlternativeSelected), проверено вживую (колонна 10 машин: 8,2 → 8,3 мин при смене маршрута); **B14** OnMapStyleLoaded восстанавливает подсветку узкого места из _lastBottleneck; **B15** проверка dxcompiler.dll в сборке, SHA-256 архива натива и 	ar.extractall(filter='data') в etch_native.py. Сборка без предупреждений, 67/67 проверок, дистрибутив пересобран.
