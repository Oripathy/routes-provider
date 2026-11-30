using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using BruTile.MbTiles;
using Mapsui;
using Mapsui.Extensions;
using Mapsui.Layers;
using Mapsui.Nts;
using Mapsui.Styles;
using Mapsui.Tiling.Layers;
using Microsoft.Win32;
using NetTopologySuite.Geometries;
using SQLite;
using WRoutes.App.Services;
using WRoutes.Core;
using WRoutes.Core.Convoy;
using WRoutes.Core.Domain;
using WRoutes.Core.Flow;
using WRoutes.Core.Routing;
using WRoutes.Core.Scenarios;
using WRoutes.Core.Units;
using WRoutes.Data.Export;
using WRoutes.Data.Storage;
using Point = System.Windows.Point;

namespace WRoutes.App;

public partial class MainWindow : Window
{
    private static readonly Color RoadColor = Color.FromArgb(150, 130, 140, 150);
    private static readonly Color BridgeColor = Color.FromArgb(190, 190, 160, 60);
    private static readonly Color BlockedColor = Color.FromArgb(230, 220, 60, 60);
    private static readonly Color CapacityColor = Color.FromArgb(230, 200, 120, 255);
    private static readonly Color RouteColor = Color.FromArgb(255, 60, 150, 255);
    private static readonly Color FlowColor = Color.FromArgb(220, 90, 215, 200);
    private static readonly Color StartColor = Color.FromArgb(255, 70, 200, 90);
    private static readonly Color EndColor = Color.FromArgb(255, 240, 180, 40);

    private readonly HashSet<int> _blocked = new();
    private readonly Dictionary<int, int> _capacityOverrides = new();
    private readonly MemoryLayer _roadsLayer;
    private readonly MemoryLayer _blockedLayer;
    private readonly MemoryLayer _capacityLayer;
    private readonly MemoryLayer _flowLayer;
    private readonly MemoryLayer _routeLayer;
    private readonly MemoryLayer _bottleneckLayer;
    private readonly MemoryLayer _markersLayer;

    private RoadGraph? _graph;
    private NodeId? _from;
    private NodeId? _to;
    private Point _pressPoint;

    // Границы рёбер в мировых координатах: без них поиск ближайшего ребра на регионе
    // перебирал бы миллионы участков на каждый клик.
    private double[]? _minX;
    private double[]? _minY;
    private double[]? _maxX;
    private double[]? _maxY;
    private bool _fitPending;
    private Route? _lastRoute;
    private IReadOnlyList<Route> _lastAlternatives = Array.Empty<Route>();
    private FlowSolution? _lastFlow;
    private string? _graphFile;
    private TileLayer? _basemapLayer;
    private System.Windows.Threading.DispatcherTimer? _viewportTimer;

    public MainWindow()
    {
        InitializeComponent();

        var map = new Map { BackColor = Color.FromArgb(255, 28, 28, 30) };
        _roadsLayer = new MemoryLayer { Name = "Дороги" };
        _blockedLayer = new MemoryLayer { Name = "Перекрытия" };
        _capacityLayer = new MemoryLayer { Name = "Ёмкости" };
        _flowLayer = new MemoryLayer { Name = "Поток" };
        _routeLayer = new MemoryLayer { Name = "Маршрут" };
        _bottleneckLayer = new MemoryLayer { Name = "Узкое место" };
        _markersLayer = new MemoryLayer { Name = "Точки" };

        map.Layers.Add(_roadsLayer);
        map.Layers.Add(_blockedLayer);
        map.Layers.Add(_capacityLayer);
        map.Layers.Add(_flowLayer);
        map.Layers.Add(_routeLayer);
        map.Layers.Add(_bottleneckLayer);
        map.Layers.Add(_markersLayer);
        MapControl.Map = map;
        UpdateGraphChrome();
        PanelScroll.ScrollToTop();

        MapControl.PreviewMouseLeftButtonDown += (_, e) => _pressPoint = e.GetPosition(MapControl);
        MapControl.PreviewMouseLeftButtonUp += OnMapClick;

        foreach (var box in new[] { HeightBox, WeightBox, SpeedBox, CountBox, HeadwayBox })
        {
            box.LostFocus += (_, _) => RecomputeIfReady();
        }

        LoadSlider.ValueChanged += (_, _) => RecomputeIfReady();

        // До раскладки окна вьюпорт равен 0×0, и подгонка под граф не срабатывает.
        MapControl.Loaded += (_, _) =>
        {
            FitIfPending();
            TryAutoLoadGraph();
            ApplyPointsFromArgs(Environment.GetCommandLineArgs());
            ApplyViewFromArgs(Environment.GetCommandLineArgs());
        };
        MapControl.SizeChanged += (_, _) => FitIfPending();
        MapControl.Map.Navigator.ViewportChanged += (_, _) => ScheduleViewportRedraw();

        var cli = Environment.GetCommandLineArgs();
        if (cli.Length > 1 && File.Exists(cli[1]))
        {
            LoadGraphFile(cli[1], ParseBbox(cli));
            ApplyDemoRoute(cli);
        }
    }

    /// <summary>Разбирает --bbox minLon,minLat,maxLon,maxLat для загрузки области.</summary>
    private static GraphBounds? ParseBbox(string[] cli)
    {
        var index = Array.IndexOf(cli, "--bbox");
        if (index < 0 || index + 1 >= cli.Length)
        {
            return null;
        }

        var parts = cli[index + 1].Split(',');
        if (parts.Length != 4)
        {
            return null;
        }

        var values = new double[4];
        for (var i = 0; i < 4; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
            {
                return null;
            }
        }

        return GraphBounds.FromCorners(values[1], values[0], values[3], values[2]);
    }

    /// <summary>Демонстрационный маршрут из аргументов: graph.bin --route lat,lon lat,lon.</summary>
    private void ApplyDemoRoute(string[] cli)
    {
        var index = Array.IndexOf(cli, "--route");
        if (_graph is null || index < 0 || index + 2 >= cli.Length)
        {
            return;
        }

        if (!TryParse(cli[index + 1], out var from) || !TryParse(cli[index + 2], out var to))
        {
            return;
        }

        var convoyIndex = Array.IndexOf(cli, "--convoy");
        if (convoyIndex > 0 && convoyIndex + 1 < cli.Length)
        {
            CountBox.Text = cli[convoyIndex + 1];
        }

        // Окно ещё не разложено: считаем после первой раскладки, иначе зум не сработает.
        Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Loaded,
            new Action(() =>
            {
                if (_graph is null)
                {
                    return;
                }

                _from = PathFinder.NearestNode(_graph, from);
                _to = PathFinder.NearestNode(_graph, to);
                DrawMarkers();
                ComputeRoute();

                if (_lastRoute is { } route)
                {
                    FitToRoute(route);
                }
                else
                {
                    FitToGraph();
                }

                if (Array.IndexOf(cli, "--flow") >= 0)
                {
                    OnFlow(this, new RoutedEventArgs());
                }

                var saveIndex = Array.IndexOf(cli, "--save-scenario");
                if (saveIndex > 0 && saveIndex + 1 < cli.Length)
                {
                    SaveScenarioFile(cli[saveIndex + 1], out var message);
                    Diag(message);
                }

                var exportIndex = Array.IndexOf(cli, "--export");
                if (exportIndex > 0 && exportIndex + 1 < cli.Length)
                {
                    ExportGeoJsonFile(cli[exportIndex + 1]);
                }
            }));
    }

    /// <summary>Показывает маршрут целиком: на масштабе округа линия в 4 км не видна.</summary>
    private void FitToRoute(Route route)
    {
        if (_graph is null || route.EdgeCount == 0)
        {
            return;
        }

        var minX = double.MaxValue;
        var minY = double.MaxValue;
        var maxX = double.MinValue;
        var maxY = double.MinValue;

        foreach (var id in route.Edges)
        {
            foreach (var point in _graph.Geometry(_graph.Edge(id)))
            {
                var (x, y) = WorldMercator.FromGeo(point);
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }
        }

        if (minX > maxX || minY > maxY)
        {
            return;
        }

        var padX = Math.Max((maxX - minX) * 0.2, 500);
        var padY = Math.Max((maxY - minY) * 0.2, 500);
        MapControl.Map.Navigator.ZoomToBox(new MRect(minX - padX, minY - padY, maxX + padX, maxY + padY));
        Diag($"зум к маршруту: {minX:0},{minY:0}..{maxX:0},{maxY:0}");
    }

    private static bool TryParse(string value, out GeoPoint point)
    {
        point = default;
        var parts = value.Split(',');
        if (parts.Length != 2
            || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
            || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon))
        {
            return false;
        }

        point = GeoPoint.Create(lat, lon);
        return true;
    }

    private void OnLoadGraph(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Файл графа",
            Filter = "Граф (*.bin)|*.bin|Все файлы (*.*)|*.*",
        };

        if (dialog.ShowDialog() == true)
        {
            LoadGraphFile(dialog.FileName);
        }
    }

    private void OnOpenBasemap(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Подложка MBTiles",
            Filter = "MBTiles (*.mbtiles)|*.mbtiles|Все файлы (*.*)|*.*",
        };

        if (dialog.ShowDialog() == true)
        {
            LoadBasemapFile(dialog.FileName);
        }
    }

    private void OnRemoveBasemap(object sender, RoutedEventArgs e) => RemoveBasemap();

    /// <summary>Подложка из MBTiles: тайлы читаются с диска, сеть не нужна.</summary>
    private void LoadBasemapFile(string path)
    {
        try
        {
            RemoveBasemap();
            var source = new MbTilesTileSource(new SQLiteConnectionString(path, false));
            _basemapLayer = new TileLayer(source) { Name = "Подложка" };
            MapControl.Map.Layers.Insert(0, _basemapLayer);
            MapControl.Refresh();
            Status($"Подложка загружена: {Path.GetFileName(path)}");
            Diag($"подложка: {path}");
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, "Не удалось загрузить подложку", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RemoveBasemap()
    {
        if (_basemapLayer is null)
        {
            return;
        }

        MapControl.Map.Layers.Remove(_basemapLayer);
        _basemapLayer = null;
        MapControl.Refresh();
    }

    /// <summary>Ищет подложку рядом с графом: basemap.mbtiles или &lt;имя графа&gt;.mbtiles.</summary>
    private void TryAutoBasemap(string graphPath)
    {
        var directory = Path.GetDirectoryName(graphPath);
        if (directory is null)
        {
            return;
        }

        var graphName = Path.GetFileName(graphPath);
        var baseName = graphName.Replace(".graph.bin", string.Empty, StringComparison.OrdinalIgnoreCase);
        var candidates = new[]
        {
            Path.Combine(directory, "basemap.mbtiles"),
            Path.Combine(directory, baseName + ".mbtiles"),
            Path.Combine(directory, Path.GetFileNameWithoutExtension(graphName) + ".mbtiles"),
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                LoadBasemapFile(candidate);
                return;
            }
        }
    }

    /// <summary>
    /// Ищет готовый граф рядом с приложением: <c>*.graph.bin</c> или <c>graph.bin</c>
    /// в папке exe и в подпапке <c>data</c>. Так поставка открывается без диалогов.
    /// </summary>
    private void TryAutoLoadGraph()
    {
        if (_graph is not null)
        {
            return;
        }

        var directories = new[]
        {
            AppContext.BaseDirectory,
            Path.Combine(AppContext.BaseDirectory, "data"),
        };

        foreach (var directory in directories)
        {
            if (!Directory.Exists(directory))
            {
                continue;
            }

            var candidates = Directory.GetFiles(directory, "*.graph.bin")
                .Concat(Directory.GetFiles(directory, "graph.bin"))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (candidates.Count == 0)
            {
                continue;
            }

            Status($"Загрузка графа {Path.GetFileName(candidates[0])}…");
            LoadGraphFile(candidates[0], ParseBbox(Environment.GetCommandLineArgs()));
            return;
        }
    }

    /// <summary>Точки из аргументов: --from lat,lon --to lat,lon — тот же путь, что и клики.</summary>
    private void ApplyPointsFromArgs(string[] cli)
    {
        if (_graph is null)
        {
            return;
        }

        var fromIndex = Array.IndexOf(cli, "--from");
        var toIndex = Array.IndexOf(cli, "--to");
        if (fromIndex < 0 || fromIndex + 1 >= cli.Length || toIndex < 0 || toIndex + 1 >= cli.Length)
        {
            return;
        }

        if (!TryParse(cli[fromIndex + 1], out var from) || !TryParse(cli[toIndex + 1], out var to))
        {
            return;
        }

        _from = PathFinder.NearestNode(_graph, from);
        _to = PathFinder.NearestNode(_graph, to);
        DrawMarkers();
        RecomputeIfReady();
        if (_lastRoute is { } route)
        {
            FitToRoute(route);
        }

        Diag($"точки из аргументов: {_from?.Value} → {_to?.Value}");
    }

    /// <summary>Показывает заданную точку с заданным зумом: --center lat,lon --zoom 10.</summary>
    private void ApplyViewFromArgs(string[] cli)
    {
        var centerIndex = Array.IndexOf(cli, "--center");
        if (centerIndex < 0 || centerIndex + 1 >= cli.Length || !TryParse(cli[centerIndex + 1], out var center))
        {
            return;
        }

        var zoom = 10;
        var zoomIndex = Array.IndexOf(cli, "--zoom");
        if (zoomIndex > 0 && zoomIndex + 1 < cli.Length)
        {
            int.TryParse(cli[zoomIndex + 1], out zoom);
        }

        zoom = Math.Clamp(zoom, 3, 18);
        var (x, y) = WorldMercator.FromGeo(center);
        var resolution = 156543.03392804097 * Math.Cos(center.Lat * Math.PI / 180) / Math.Pow(2, zoom);
        MapControl.Map.Navigator.CenterOnAndZoomTo(new MPoint(x, y), resolution);
        Diag($"вид из аргументов: {center.Lat:0.####},{center.Lon:0.####} z{zoom} res={resolution:0.##}");
    }

    /// <summary>Поле ёмкости нужно только в соответствующем режиме.</summary>
    private void OnModeChanged(object sender, RoutedEventArgs e)
    {
        if (CapacityPanel is null || MapControl is null)
        {
            return;
        }

        CapacityPanel.Visibility = ModeCapacity.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        MapControl.Cursor = System.Windows.Input.Cursors.Cross;
    }

    /// <summary>Перезагружает граф только в пределах текущего вида: память падает до размера области.</summary>
    private void OnLoadVisibleArea(object sender, RoutedEventArgs e)
    {
        if (_graph is null || _graphFile is null)
        {
            Status("Сначала загрузите граф.");
            return;
        }

        var extent = MapControl.Map.Navigator.Viewport.ToExtent();
        var lower = WorldMercator.ToGeo(extent.MinX, extent.MinY);
        var upper = WorldMercator.ToGeo(extent.MaxX, extent.MaxY);
        var bounds = GraphBounds.FromCorners(lower.Lat, lower.Lon, upper.Lat, upper.Lon);
        LoadGraphFile(_graphFile, bounds);
        Status($"Загружена область {bounds.MinLat:0.###}..{bounds.MaxLat:0.###} с.ш., " +
               $"{bounds.MinLon:0.###}..{bounds.MaxLon:0.###} в.д.");
    }

    private void OnLoadWholeGraph(object sender, RoutedEventArgs e)
    {
        if (_graphFile is null)
        {
            Status("Сначала загрузите граф.");
            return;
        }

        LoadGraphFile(_graphFile);
    }

    private void OnSaveScenario(object sender, RoutedEventArgs e)
    {
        if (_graph is null)
        {
            Status("Сначала загрузите граф.");
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Сохранить сценарий",
            Filter = "Сценарий (*.json)|*.json",
            FileName = "scenario.json",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        SaveScenarioFile(dialog.FileName, out var message);
        Status(message);
    }

    private void SaveScenarioFile(string path, out string message)
    {
        if (_graph is null)
        {
            message = "Сначала загрузите граф.";
            return;
        }

        var scenario = BuildScenario();
        var state = new ScenarioState(
            scenario.Vehicle,
            scenario.Load,
            scenario.Blocked.ToArray(),
            scenario.CapacityOverrides.ToDictionary(pair => pair.Key, pair => pair.Value.Value),
            _from,
            _to,
            _graphFile);

        ScenarioStore.Save(state, path);
        message = $"Сценарий сохранён: {path}";
    }

    private void ExportGeoJsonFile(string path)
    {
        if (_graph is null || _lastRoute is null)
        {
            return;
        }

        var scenario = BuildScenario();
        File.WriteAllText(path, Exporter.RouteToGeoJson(_graph, _lastRoute, scenario.Vehicle, scenario.Load));
        Diag($"экспорт GeoJSON: {path}");
    }

    private void ExportGeoJsonDialog()
    {
        if (_graph is null || _lastRoute is null)
        {
            Status("Сначала постройте маршрут.");
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Экспорт маршрута",
            Filter = "GeoJSON (*.geojson)|*.geojson",
            FileName = "route.geojson",
        };

        if (dialog.ShowDialog() == true)
        {
            ExportGeoJsonFile(dialog.FileName);
            Status($"Маршрут сохранён: {dialog.FileName}");
        }
    }

    private void OnLoadScenario(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Загрузить сценарий",
            Filter = "Сценарий (*.json)|*.json",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        ScenarioState state;
        try
        {
            state = ScenarioStore.Load(dialog.FileName);
        }
        catch (CoreException error)
        {
            MessageBox.Show(error.Message, "Не удалось загрузить сценарий", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        ApplyVehicle(state.Vehicle);
        LoadSlider.Value = state.Load;

        _blocked.Clear();
        foreach (var edge in state.Blocked)
        {
            _blocked.Add(edge.Value);
        }

        _capacityOverrides.Clear();
        foreach (var (edge, capacity) in state.Capacity)
        {
            _capacityOverrides[edge.Value] = capacity;
        }

        _from = state.From;
        _to = state.To;
        DrawBlocked();
        DrawCapacityOverrides();
        DrawMarkers();
        _routeLayer.Features = Array.Empty<IFeature>();
        _routeLayer.DataHasChanged();

        if (_from is not null && _to is not null)
        {
            ComputeRoute();
        }

        var mismatch = state.GraphFile is not null
                       && _graphFile is not null
                       && !string.Equals(Path.GetFileName(state.GraphFile), Path.GetFileName(_graphFile), StringComparison.OrdinalIgnoreCase);

        Status(mismatch
            ? $"Сценарий загружен, но собран для «{state.GraphFile}» — номера участков могут не совпадать."
            : $"Сценарий загружен: {dialog.FileName}");
    }

    private void ApplyVehicle(Vehicle vehicle)
    {
        HeightBox.Text = vehicle.Height.Value.ToString("0.##", CultureInfo.InvariantCulture);
        WeightBox.Text = vehicle.WeightTonnes.ToString("0.##", CultureInfo.InvariantCulture);
        SpeedBox.Text = vehicle.MaxSpeed.Value.ToString("0.##", CultureInfo.InvariantCulture);
        CountBox.Text = vehicle.Count.ToString(CultureInfo.InvariantCulture);
        HeadwayBox.Text = vehicle.Headway.Value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private void OnExportGeoJson(object sender, RoutedEventArgs e) => ExportGeoJsonDialog();

    private void OnExportCsv(object sender, RoutedEventArgs e)
    {
        if (_graph is null)
        {
            Status("Сначала загрузите граф.");
            return;
        }

        IReadOnlyList<Route> routes = _lastAlternatives.Count > 0
            ? _lastAlternatives
            : _lastRoute is null
                ? Array.Empty<Route>()
                : new[] { _lastRoute };

        if (routes.Count == 0)
        {
            Status("Сначала постройте маршрут.");
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Экспорт вариантов",
            Filter = "CSV (*.csv)|*.csv",
            FileName = "routes.csv",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        File.WriteAllText(dialog.FileName, Exporter.RoutesToCsv(_graph, routes));
        Status($"Варианты сохранены: {dialog.FileName}");
    }

    private void OnExportFlowCsv(object sender, RoutedEventArgs e)
    {
        if (_graph is null || _lastFlow is null)
        {
            Status("Сначала посчитайте пропускную способность.");
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Экспорт потоков",
            Filter = "CSV (*.csv)|*.csv",
            FileName = "flow.csv",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        File.WriteAllText(dialog.FileName, Exporter.FlowToCsv(_graph, _lastFlow));
        Status($"Потоки сохранены: {dialog.FileName}");
    }

    /// <summary>Загружает граф из файла и готовит карту. Вынесено ради запуска из командной строки.</summary>
    public void LoadGraphFile(string path, GraphBounds? bounds = null)
    {
        try
        {
            _graph = GraphStore.Load(path, bounds);
            _graphFile = path;
        }
        catch (CoreException error)
        {
            MessageBox.Show(error.Message, "Не удалось загрузить граф", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _blocked.Clear();
        _capacityOverrides.Clear();
        _from = null;
        _to = null;
        _routeLayer.Features = Array.Empty<IFeature>();
        _markersLayer.Features = Array.Empty<IFeature>();
        _blockedLayer.Features = Array.Empty<IFeature>();
        _bottleneckLayer.Features = Array.Empty<IFeature>();
        _flowLayer.Features = Array.Empty<IFeature>();
        _capacityLayer.Features = Array.Empty<IFeature>();
        CapacityText.Text = "Переопределений ёмкости: 0";
        ConvoyText.Text = string.Empty;
        FlowText.Text = string.Empty;
        FlowList.ItemsSource = null;
        _lastAlternatives = Array.Empty<Route>();
        _lastFlow = null;

        DrawRoads();
        BuildEdgeBoxes();
        FitToGraph();
        TryAutoBasemap(path);
        var area = bounds is null ? "весь граф" : "область";
        Status($"Загружен {area}: {_graph.NodeCount} узлов, {_graph.EdgeCount} рёбер. Выберите точку А на карте.");
        Diag($"память графа: {GC.GetTotalMemory(false) / (1024 * 1024):0} МБ, узлов {_graph.NodeCount}, рёбер {_graph.EdgeCount}");
        UpdateGraphChrome();
        Diag($"загружен граф: рёбер {_graph.EdgeCount}, слоёв {MapControl.Map.Layers.Count}, " +
             $"в roads {(_roadsLayer.Features as System.Collections.ICollection)?.Count}");
    }

    /// <summary>Диагностика запуска: во временную папку, а если она закрыта — рядом с exe.</summary>
    private static readonly string DiagPath = ResolveDiagPath();

    private static string ResolveDiagPath()
    {
        try
        {
            var directory = Path.Combine(Path.GetTempPath(), "WRoutes");
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, "probe.tmp");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return Path.Combine(directory, "diag.log");
        }
        catch
        {
            return Path.Combine(AppContext.BaseDirectory, "diag.log");
        }
    }

    private static void Diag(string message)
    {
        try
        {
            File.AppendAllText(DiagPath, $"{DateTime.Now:O} {message}{Environment.NewLine}");
        }
        catch
        {
            // диагностика не должна ронять приложение
        }
    }

    private void DrawRoads()
    {
        RedrawVisibleRoads();
    }

    private void ScheduleViewportRedraw()
    {
        if (_graph is null)
        {
            return;
        }

        if (_viewportTimer is null)
        {
            _viewportTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(300),
            };
            _viewportTimer.Tick += (_, _) =>
            {
                _viewportTimer?.Stop();
                RedrawVisibleRoads();
            };
        }

        _viewportTimer.Stop();
        _viewportTimer.Start();
    }

    /// <summary>
    /// Рисует только участки в видимой области: на регионе это тысячи рёбер вместо
    /// четырёх миллионов, иначе зум в город занимал бы десятки секунд.
    /// </summary>
    private void RedrawVisibleRoads()
    {
        if (_graph is null)
        {
            return;
        }

        var extent = MapControl.Map.Navigator.Viewport.ToExtent();
        if (extent.Width <= 0 || extent.Height <= 0)
        {
            return;
        }

        var selected = SelectVisibleEdges(extent);
        var features = selected.Count <= 30_000 ? DetailedRoads(selected) : GroupedRoads(selected);

        _roadsLayer.Features = features;
        _roadsLayer.DataHasChanged();
        Diag($"видимых рёбер {selected.Count}, объектов {features.Count}, res={MapControl.Map.Navigator.Viewport.Resolution:0}");
    }

    private List<int> SelectVisibleEdges(MRect extent)
    {
        const double margin = 400;
        var result = new List<int>(4096);

        for (var i = 0; i < _graph!.EdgeCount; i++)
        {
            if (_minX is null)
            {
                result.Add(i);
                continue;
            }

            if (_maxX![i] < extent.MinX - margin || _minX[i] > extent.MaxX + margin
                || _maxY![i] < extent.MinY - margin || _minY![i] > extent.MaxY + margin)
            {
                continue;
            }

            result.Add(i);
        }

        // Слишком много — оставляем только основные классы, иначе отрисовка не успевает.
        if (result.Count > 150_000)
        {
            result = result.Where(i => IsMainClass(_graph!.Edge(new EdgeId(i)).Class)).ToList();
        }

        return result;
    }

    private static bool IsMainClass(RoadClass roadClass) => roadClass is
        RoadClass.Motorway or RoadClass.Trunk or RoadClass.Primary or RoadClass.Secondary or RoadClass.Tertiary;

    private List<IFeature> DetailedRoads(List<int> indices)
    {
        var features = new List<IFeature>(indices.Count);
        foreach (var i in indices)
        {
            var edge = _graph!.Edge(new EdgeId(i));
            var line = ToLineString(_graph.Geometry(edge));
            if (line is null)
            {
                continue;
            }

            var feature = new GeometryFeature(line);
            var bridge = edge.Flags.HasFlag(EdgeFlags.Bridge);
            feature.Styles.Add(new VectorStyle
            {
                Line = new Pen(bridge ? BridgeColor : RoadColor, bridge ? 1.8 : 1.0),
                Fill = null,
            });
            features.Add(feature);
        }

        return features;
    }

    private List<IFeature> GroupedRoads(List<int> indices)
    {
        const int perClassCap = 12_000;

        var classes = new[]
        {
            RoadClass.Motorway,
            RoadClass.Trunk,
            RoadClass.Primary,
            RoadClass.Secondary,
            RoadClass.Tertiary,
        };

        var features = new List<IFeature>(classes.Length);
        foreach (var roadClass in classes)
        {
            var matching = new List<int>();
            foreach (var i in indices)
            {
                if (_graph!.Edge(new EdgeId(i)).Class == roadClass)
                {
                    matching.Add(i);
                }
            }

            if (matching.Count == 0)
            {
                continue;
            }

            // Прореживание: на масштабе региона достаточно каждого N-го участка,
            // иначе десятки тысяч линий не успевают рисоваться.
            var step = Math.Max(1, matching.Count / perClassCap);
            var lines = new List<LineString>(Math.Min(matching.Count, perClassCap));
            for (var k = 0; k < matching.Count; k += step)
            {
                var line = ToLineString(_graph!.Geometry(_graph.Edge(new EdgeId(matching[k]))));
                if (line is not null)
                {
                    lines.Add(line);
                }
            }

            if (lines.Count == 0)
            {
                continue;
            }

            var feature = new GeometryFeature(new MultiLineString(lines.ToArray()));
            feature.Styles.Add(new VectorStyle
            {
                Line = new Pen(RoadColor, ClassWidth(roadClass)),
                Fill = null,
            });
            features.Add(feature);
        }

        return features;
    }

    private static double ClassWidth(RoadClass roadClass) => roadClass switch
    {
        RoadClass.Motorway => 2.2,
        RoadClass.Trunk => 2.0,
        RoadClass.Primary => 1.7,
        RoadClass.Secondary => 1.3,
        _ => 1.0,
    };

    private void OnMapClick(object sender, MouseButtonEventArgs e)
    {
        if (_graph is null)
        {
            return;
        }

        var position = e.GetPosition(MapControl);
        if (Math.Abs(position.X - _pressPoint.X) > 6 || Math.Abs(position.Y - _pressPoint.Y) > 6)
        {
            return;
        }

        var world = MapControl.Map.Navigator.Viewport.ScreenToWorld(position.X, position.Y);
        var geo = WorldMercator.ToGeo(world.X, world.Y);

        if (ModeBlock.IsChecked == true)
        {
            ToggleNearestEdge(geo);
            return;
        }

        if (ModeCapacity.IsChecked == true)
        {
            SetNearestEdgeCapacity(geo);
            return;
        }

        var node = PathFinder.NearestNode(_graph, geo);
        var placeTarget = ModeB.IsChecked == true;
        if (ModeA.IsChecked == true)
        {
            _from = node;
            // Следующий клик логично ставит точку Б — не заставляем переключать режим вручную.
            ModeB.IsChecked = true;
        }
        else
        {
            _to = node;
        }

        DrawMarkers();
        Status($"Точка {(ModeA.IsChecked == true ? "А" : "Б")}: узел {node.Value}. " +
               (_from is not null && _to is not null ? "Маршрут считается автоматически." : "Выберите вторую точку."));

        RecomputeIfReady();

        if (placeTarget && _lastRoute is { } route)
        {
            FitToRoute(route);
        }
    }

    /// <summary>Пересчитывает маршрут, когда заданы обе точки: отдельная кнопка не нужна.</summary>
    private void RecomputeIfReady()
    {
        if (_graph is not null && _from is not null && _to is not null)
        {
            ComputeRoute();
        }
    }

    /// <summary>Перетаскивание файлов в окно: граф и подложка.</summary>
    private void OnFileDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
        {
            return;
        }

        foreach (var file in files)
        {
            if (file.EndsWith(".mbtiles", StringComparison.OrdinalIgnoreCase))
            {
                LoadBasemapFile(file);
            }
            else if (file.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
            {
                LoadGraphFile(file);
            }
        }
    }

    /// <summary>Выбор варианта в списке показывает его на карте.</summary>
    private void OnAlternativeSelected(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_graph is null)
        {
            return;
        }

        var index = AlternativesList.SelectedIndex;
        if (index < 0 || index >= _lastAlternatives.Count)
        {
            return;
        }

        var route = _lastAlternatives[index];
        DrawRoute(route);
        ShowRoute(route);
    }

    private void BuildEdgeBoxes()
    {
        if (_graph is null)
        {
            return;
        }

        var count = _graph.EdgeCount;
        _minX = new double[count];
        _minY = new double[count];
        _maxX = new double[count];
        _maxY = new double[count];

        for (var i = 0; i < count; i++)
        {
            var points = _graph.Geometry(_graph.Edge(new EdgeId(i)));
            var minX = double.MaxValue;
            var minY = double.MaxValue;
            var maxX = double.MinValue;
            var maxY = double.MinValue;

            foreach (var point in points)
            {
                var (x, y) = WorldMercator.FromGeo(point);
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }

            if (points.Length == 0)
            {
                minX = minY = maxX = maxY = 0;
            }

            _minX[i] = minX;
            _minY[i] = minY;
            _maxX[i] = maxX;
            _maxY[i] = maxY;
        }
    }

    private void ToggleNearestEdge(GeoPoint geo)
    {
        var best = FindNearestEdge(geo);
        if (best < 0)
        {
            return;
        }

        if (!_blocked.Remove(best))
        {
            _blocked.Add(best);
        }

        DrawBlocked();
        if (_from is not null && _to is not null)
        {
            ComputeRoute();
        }

        Status($"Перекрытий: {_blocked.Count}");
    }

    /// <summary>Задаёт ёмкость ближайшему участку: ремонт, реверс, ограничение.</summary>
    private void SetNearestEdgeCapacity(GeoPoint geo)
    {
        var best = FindNearestEdge(geo);
        if (best < 0)
        {
            return;
        }

        var capacity = Math.Max(1, (int)Math.Round(Parse(CapacityBox.Text, 300)));
        if (_capacityOverrides.TryGetValue(best, out var existing) && existing == capacity)
        {
            _capacityOverrides.Remove(best);
        }
        else
        {
            _capacityOverrides[best] = capacity;
        }

        DrawCapacityOverrides();
        if (_from is not null && _to is not null)
        {
            ComputeRoute();
        }

        Status($"Переопределений ёмкости: {_capacityOverrides.Count}");
    }

    private int FindNearestEdge(GeoPoint geo)
    {
        if (_graph is null)
        {
            return -1;
        }

        var world = WorldMercator.FromGeo(geo);
        var best = -1;
        var bestDistance = double.MaxValue;
        const double threshold = 400;
        var minX = _minX;
        var minY = _minY;
        var maxX = _maxX;
        var maxY = _maxY;

        for (var i = 0; i < _graph.EdgeCount; i++)
        {
            if (minX is not null && minY is not null && maxX is not null && maxY is not null
                && (world.X < minX[i] - threshold || world.X > maxX[i] + threshold
                    || world.Y < minY[i] - threshold || world.Y > maxY[i] + threshold))
            {
                continue;
            }

            var edge = _graph.Edge(new EdgeId(i));
            var points = _graph.Geometry(edge);
            for (var k = 1; k < points.Length; k++)
            {
                var a = WorldMercator.FromGeo(points[k - 1]);
                var b = WorldMercator.FromGeo(points[k]);
                var distance = DistanceToSegment(world, a, b);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }
        }

        return best >= 0 && bestDistance <= threshold ? best : -1;
    }

    private void DrawCapacityOverrides()
    {
        if (_graph is null)
        {
            return;
        }

        var features = new List<IFeature>(_capacityOverrides.Count);
        foreach (var index in _capacityOverrides.Keys)
        {
            var line = ToLineString(_graph.Geometry(_graph.Edge(new EdgeId(index))));
            if (line is null)
            {
                continue;
            }

            var feature = new GeometryFeature(line);
            feature.Styles.Add(new VectorStyle { Line = new Pen(CapacityColor, 3.5), Fill = null });
            features.Add(feature);
        }

        _capacityLayer.Features = features;
        _capacityLayer.DataHasChanged();
        CapacityText.Text = $"Переопределений ёмкости: {_capacityOverrides.Count}";
    }

    private void DrawBlocked()
    {
        if (_graph is null)
        {
            return;
        }

        var features = new List<IFeature>();
        foreach (var index in _blocked)
        {
            var line = ToLineString(_graph.Geometry(_graph.Edge(new EdgeId(index))));
            if (line is null)
            {
                continue;
            }

            var feature = new GeometryFeature(line);
            feature.Styles.Add(new VectorStyle { Line = new Pen(BlockedColor, 3.0), Fill = null });
            features.Add(feature);
        }

        _blockedLayer.Features = features;
        _blockedLayer.DataHasChanged();
        BlockedText.Text = $"Перекрытий: {_blocked.Count}";
    }

    private void DrawMarkers()
    {
        if (_graph is null)
        {
            return;
        }

        var features = new List<IFeature>();

        if (_from is { } from)
        {
            features.Add(Marker(_graph.Position(from), StartColor));
        }

        if (_to is { } to)
        {
            features.Add(Marker(_graph.Position(to), EndColor));
        }

        _markersLayer.Features = features;
        _markersLayer.DataHasChanged();
    }

    private static IFeature Marker(GeoPoint point, Color color, double radiusMeters = 60)
    {
        var (x, y) = WorldMercator.FromGeo(point);
        var coordinates = new Coordinate[17];
        for (var i = 0; i < 16; i++)
        {
            var angle = i * Math.PI / 8;
            coordinates[i] = new Coordinate(x + (radiusMeters * Math.Cos(angle)), y + (radiusMeters * Math.Sin(angle)));
        }

        coordinates[16] = coordinates[0];

        var feature = new GeometryFeature(new Polygon(new LinearRing(coordinates)));
        feature.Styles.Add(new VectorStyle
        {
            Fill = new Brush(color),
            Outline = new Pen(Color.Black, 1),
        });
        return feature;
    }

    private void OnRoute(object sender, RoutedEventArgs e)
    {
        if (_graph is null)
        {
            Status("Сначала загрузите граф.");
            return;
        }

        if (_from is null || _to is null)
        {
            Status("Выберите точку А и точку Б.");
            return;
        }

        ComputeRoute();
    }

    private void ComputeRoute()
    {
        if (_graph is null || _from is null || _to is null)
        {
            return;
        }

        var scenario = BuildScenario();
        var cost = new CostModel { VehicleSpeed = Kph.Create(Parse(SpeedBox.Text, 60)) };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var route = PathFinder.Shortest(_graph, scenario, cost, _from.Value, _to.Value);
        _lastRoute = route;
        Diag($"маршрут: {route?.EdgeCount ?? 0} участков за {watch.ElapsedMilliseconds} мс");

        if (route is null)
        {
            _routeLayer.Features = Array.Empty<IFeature>();
            _routeLayer.DataHasChanged();
            RouteTimeText.Text = "—";
            RouteDistanceText.Text = "маршрута нет";
            RouteSegmentsText.Text = string.Empty;
            ConvoyText.Text = string.Empty;
            DrawBottleneck(null);
            _lastAlternatives = Array.Empty<Route>();
            AlternativesList.ItemsSource = null;
            Status("Маршрут не найден: все варианты перекрыты или не проходят по габаритам.");
            return;
        }

        DrawRoute(route);
        ShowRoute(route);
        ShowConvoy(scenario, cost, route);
        ShowAlternatives(scenario, cost);
    }

    /// <summary>Колонна: прибытие последней машины, ожидание и узкое место.</summary>
    private void ShowConvoy(Scenario scenario, CostModel cost, Route route)
    {
        if (_graph is null)
        {
            return;
        }

        var timeline = ConvoyEstimator.Estimate(_graph, route, scenario, cost);

        if (scenario.Vehicle.Count <= 1)
        {
            ConvoyText.Text = "Колонна: одна машина";
            DrawBottleneck(null);
            return;
        }

        var bottleneck = timeline.Bottleneck;
        ConvoyText.Text =
            $"Колонна {scenario.Vehicle.Count}: прибытие {timeline.Arrival.Minutes:0.0} мин, " +
            $"ожидание {timeline.Waiting.Minutes:0.0} мин" +
            (bottleneck is { } b
                ? $"\nУзкое место: {b.Capacity.Value} авт/ч, {b.Spacing.Value:0} с между машинами"
                : string.Empty);

        DrawBottleneck(bottleneck);
    }

    private void DrawBottleneck(Bottleneck? bottleneck)
    {
        if (_graph is null || bottleneck is not { } b)
        {
            _bottleneckLayer.Features = Array.Empty<IFeature>();
            _bottleneckLayer.DataHasChanged();
            return;
        }

        var line = ToLineString(_graph.Geometry(_graph.Edge(b.Edge)));
        if (line is null)
        {
            return;
        }

        var feature = new GeometryFeature(line);
        feature.Styles.Add(new VectorStyle { Line = new Pen(EndColor, 8.0), Fill = null });

        var points = _graph.Geometry(_graph.Edge(b.Edge));
        var middle = points.Length > 0 ? points[points.Length / 2] : _graph.Position(_graph.Edge(b.Edge).To);
        var ring = Ring(middle, EndColor, radiusMeters: 180);

        _bottleneckLayer.Features = new[] { feature, ring };
        _bottleneckLayer.DataHasChanged();
    }

    /// <summary>
    /// Альтернативы по Yen стоят одного поиска на каждый участок маршрута. На графе
    /// в миллионы рёбер это минуты, поэтому считаем их только для небольших графов.
    /// </summary>
    private void ShowAlternatives(Scenario scenario, CostModel cost)
    {
        if (_graph is null || _from is null || _to is null)
        {
            return;
        }

        if (_graph.EdgeCount > 200_000)
        {
            _lastAlternatives = Array.Empty<Route>();
            AlternativesList.ItemsSource = new List<string>
            {
                "На графах такого размера альтернативы не считаются (слишком долго).",
            };
            return;
        }

        var routes = PathFinder.Alternatives(_graph, scenario, cost, _from.Value, _to.Value, 3);
        _lastAlternatives = routes;
        AlternativesList.ItemsSource = routes
            .Select((item, index) =>
                $"{index + 1}. {item.Distance.Kilometers:0.00} км · {item.Time.Minutes:0} мин · {item.EdgeCount} уч.")
            .ToList();
    }

    private Scenario BuildScenario()
    {
        var height = Parse(HeightBox.Text, 3.0);
        var weight = Parse(WeightBox.Text, 10);
        var speed = Parse(SpeedBox.Text, 60);
        var vehicles = Math.Max(1, (int)Math.Round(Parse(CountBox.Text, 1)));
        var headway = Math.Max(0, Parse(HeadwayBox.Text, 2));
        var vehicle = new Vehicle(
            Meters.Create(height),
            Meters.Create(2.5),
            weight,
            Kph.Create(speed),
            count: vehicles,
            headway: Seconds.Create(headway));
        var scenario = new Scenario(vehicle) { Load = LoadSlider.Value };

        foreach (var index in _blocked)
        {
            scenario.Block(new EdgeId(index));
        }

        foreach (var (index, capacity) in _capacityOverrides)
        {
            scenario.SetCapacity(new EdgeId(index), VehiclesPerHour.Create(capacity));
        }

        return scenario;
    }

    private void DrawRoute(Route route)
    {
        if (_graph is null)
        {
            return;
        }

        var coordinates = new List<Coordinate>();
        foreach (var id in route.Edges)
        {
            var geometry = _graph.Geometry(_graph.Edge(id));
            foreach (var point in geometry)
            {
                var (x, y) = WorldMercator.FromGeo(point);
                if (coordinates.Count == 0
                    || Math.Abs(coordinates[^1].X - x) > 0.01
                    || Math.Abs(coordinates[^1].Y - y) > 0.01)
                {
                    coordinates.Add(new Coordinate(x, y));
                }
            }
        }

        if (coordinates.Count < 2)
        {
            return;
        }

        var feature = new GeometryFeature(new LineString(coordinates.ToArray()));
        feature.Styles.Add(new VectorStyle { Line = new Pen(RouteColor, 4.0), Fill = null });
        _routeLayer.Features = new[] { feature };
        _routeLayer.DataHasChanged();
    }

    private void ShowRoute(Route route)
    {
        RouteTimeText.Text = $"{route.Time.Minutes:0.0} мин";
        RouteDistanceText.Text = $"{route.Distance.Kilometers:0.0} км";
        RouteSegmentsText.Text = $"участков: {route.EdgeCount}";
        Status($"Маршрут: {route.Distance.Kilometers:0.0} км за {route.Time.Minutes:0.0} мин.");
    }

    /// <summary>Пропускная способность между точками: Dinic и поток минимальной стоимости.</summary>
    private void OnFlow(object sender, RoutedEventArgs e)
    {
        if (_graph is null)
        {
            Status("Сначала загрузите граф.");
            return;
        }

        if (_from is null || _to is null)
        {
            Status("Выберите точку А и точку Б.");
            return;
        }

        if (_graph.EdgeCount > 100_000)
        {
            FlowText.Text = "На графах больше 100 тыс. рёбер поток не считается: нужен срез области.";
            return;
        }

        var scenario = BuildScenario();
        var cost = new CostModel { VehicleSpeed = Kph.Create(Parse(SpeedBox.Text, 60)) };
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var max = FlowSolver.MaxFlow(_graph, scenario, cost, _from.Value, _to.Value);
        var minCost = FlowSolver.MinCostMaxFlow(_graph, scenario, cost, _from.Value, _to.Value);
        _lastFlow = minCost;

        Diag($"поток: Dinic {max.Value.Value}, МСФ {minCost.Value.Value}, маршрутов {minCost.Paths.Count}, " +
             $"{watch.ElapsedMilliseconds} мс");

        FlowText.Text =
            $"Максимум: {max.Value.Value} авт/ч (Dinic), МСФ: {minCost.Value.Value} авт/ч, " +
            $"среднее {minCost.AverageTime.Minutes:0.0} мин";

        FlowList.ItemsSource = minCost.Paths
            .OrderByDescending(path => path.Flow.Value)
            .Take(6)
            .Select((path, index) =>
                $"{index + 1}. {path.Flow.Value} авт/ч · {DistanceKm(path.Edges):0.00} км · {path.Edges.Count} уч.")
            .ToList();

        DrawFlows(minCost);
        Status($"Пропускная способность: {minCost.Value.Value} авт/ч, среднее время {minCost.AverageTime.Minutes:0.0} мин.");
    }

    private double DistanceKm(IReadOnlyList<EdgeId> edges)
    {
        if (_graph is null)
        {
            return 0;
        }

        var meters = 0.0;
        foreach (var id in edges)
        {
            meters += _graph.Edge(id).Length.Value;
        }

        return meters / 1000.0;
    }

    private void DrawFlows(FlowSolution solution)
    {
        if (_graph is null || solution.PerEdge.Count == 0)
        {
            _flowLayer.Features = Array.Empty<IFeature>();
            _flowLayer.DataHasChanged();
            return;
        }

        var maxFlow = Math.Max(1, solution.PerEdge.Values.Max(value => value.Value));
        var features = new List<IFeature>(solution.PerEdge.Count);
        foreach (var (id, flow) in solution.PerEdge)
        {
            var line = ToLineString(_graph.Geometry(_graph.Edge(id)));
            if (line is null)
            {
                continue;
            }

            var width = 1.0 + (6.0 * flow.Value / maxFlow);
            var feature = new GeometryFeature(line);
            feature.Styles.Add(new VectorStyle { Line = new Pen(FlowColor, width), Fill = null });
            features.Add(feature);
        }

        _flowLayer.Features = features;
        _flowLayer.DataHasChanged();
    }

    private void OnResetBlocked(object sender, RoutedEventArgs e)
    {
        _blocked.Clear();
        _capacityOverrides.Clear();
        DrawBlocked();
        DrawCapacityOverrides();
        _routeLayer.Features = Array.Empty<IFeature>();
        _routeLayer.DataHasChanged();
        Status("Перекрытия и ёмкости сброшены.");
    }

    private void FitIfPending()
    {
        if (_fitPending)
        {
            FitToGraph();
        }
    }

    private void FitToGraph()
    {
        if (_graph is null || _graph.NodeCount == 0)
        {
            return;
        }

        if (MapControl.ActualWidth < 2 || MapControl.ActualHeight < 2)
        {
            _fitPending = true;
            Diag("подгонка отложена: контрол ещё не разложен");
            return;
        }

        var minX = double.MaxValue;
        var minY = double.MaxValue;
        var maxX = double.MinValue;
        var maxY = double.MinValue;

        for (var i = 0; i < _graph.NodeCount; i++)
        {
            var (x, y) = WorldMercator.FromGeo(_graph.Position(new NodeId(i)));
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);
        }

        MapControl.Map.Navigator.ZoomToBox(new MRect(minX, minY, maxX, maxY));
        _fitPending = false;

        var viewport = MapControl.Map.Navigator.Viewport;
        Diag($"bbox: {minX:0},{minY:0}..{maxX:0},{maxY:0}; " +
             $"viewport: центр {viewport.CenterX:0},{viewport.CenterY:0} res={viewport.Resolution:0.###} " +
             $"ширина {viewport.Width:0} высота {viewport.Height:0}");
    }

    private static IFeature Ring(GeoPoint point, Color color, double radiusMeters)
    {
        var (x, y) = WorldMercator.FromGeo(point);
        var coordinates = new Coordinate[17];
        for (var i = 0; i < 16; i++)
        {
            var angle = i * Math.PI / 8;
            coordinates[i] = new Coordinate(x + (radiusMeters * Math.Cos(angle)), y + (radiusMeters * Math.Sin(angle)));
        }

        coordinates[16] = coordinates[0];

        var feature = new GeometryFeature(new Polygon(new LinearRing(coordinates)));
        feature.Styles.Add(new VectorStyle
        {
            Fill = null,
            Outline = new Pen(color, 4.0),
        });
        return feature;
    }

    private static LineString? ToLineString(ReadOnlySpan<GeoPoint> points)
    {
        if (points.Length < 2)
        {
            return null;
        }

        var coordinates = new Coordinate[points.Length];
        for (var i = 0; i < points.Length; i++)
        {
            var (x, y) = WorldMercator.FromGeo(points[i]);
            coordinates[i] = new Coordinate(x, y);
        }

        return new LineString(coordinates);
    }

    private static double DistanceToSegment((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var lengthSquared = (dx * dx) + (dy * dy);

        if (lengthSquared < 1e-9)
        {
            return Math.Sqrt(((p.X - a.X) * (p.X - a.X)) + ((p.Y - a.Y) * (p.Y - a.Y)));
        }

        var t = Math.Clamp((((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / lengthSquared, 0, 1);
        var x = a.X + (t * dx);
        var y = a.Y + (t * dy);
        return Math.Sqrt(((p.X - x) * (p.X - x)) + ((p.Y - y) * (p.Y - y)));
    }

    private static double Parse(string text, double fallback) =>
        double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;

    /// <summary>Обновляет шапку и подсказку пустого состояния.</summary>
    private void UpdateGraphChrome()
    {
        EmptyState.Visibility = _graph is null ? Visibility.Visible : Visibility.Collapsed;
        GraphNameText.Text = _graph is null
            ? "граф не загружен"
            : $"{Path.GetFileName(_graphFile)} · {_graph.NodeCount:N0} узлов · {_graph.EdgeCount:N0} рёбер";
    }

    private void Status(string message) => StatusText.Text = message;
}
