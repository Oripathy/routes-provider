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
