using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.ComponentModel;
using System.Windows.Media;
using Microsoft.Win32;
using Maplibre.NativeFfi;
using WRoutes.App.MapHost;
using WRoutes.Core;
using WRoutes.Core.Convoy;
using WRoutes.Core.Config;
using WRoutes.Core.Domain;
using WRoutes.Core.Flow;
using WRoutes.Core.Geo;
using WRoutes.Core.Routing;
using WRoutes.Core.Scenarios;
using WRoutes.Core.Units;
using WRoutes.Data.Export;
using WRoutes.Data.Addressing;
using WRoutes.Data.Storage;

namespace WRoutes.App;

public partial class MainWindow : Window
{
    private readonly HashSet<int> _blocked = new();
    private readonly Dictionary<int, int> _capacityOverrides = new();
    private readonly NativeMapController _controller;

    private RoadGraph? _graph;
    private NodeId? _from;
    private NodeId? _to;

    // Границы рёбер в мировых координатах: без них поиск ближайшего ребра на регионе
    // перебирал бы миллионы участков на каждый клик.
    private double[]? _minX;
    private double[]? _minY;
    private double[]? _maxX;
    private double[]? _maxY;
    private Route? _lastRoute;
    private IReadOnlyList<Route> _lastAlternatives = Array.Empty<Route>();
    private FlowSolution? _lastFlow;
    private Bottleneck? _lastBottleneck;
    private string? _graphFile;
    private GraphBounds? _graphBounds;
    private bool _closing;
    private bool _closed;
    private bool _themeSwitching;
    private SimulationConfig _config = new();
    private AddressIndex? _addresses;
    private IReadOnlyList<AddressEntry> _addressSuggestions = Array.Empty<AddressEntry>();
    private readonly System.Windows.Threading.DispatcherTimer _addressTimer;
    private readonly System.Windows.Threading.DispatcherTimer _loadTimer;
    private System.Windows.Controls.TextBox? _activeAddressBox;
    private bool _suppressAddressTextChanged;
    private bool _suppressLoadRecompute;

    public MainWindow()
    {
        InitializeComponent();
        _addressTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _addressTimer.Tick += (_, _) =>
        {
            _addressTimer.Stop();
            RefreshAddressSuggestions();
        };
        _loadTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _loadTimer.Tick += (_, _) =>
        {
            _loadTimer.Stop();
            RecomputeIfReady();
        };
        _config = LoadStartupConfig();
        UpdateGraphChrome();
        PanelScroll.ScrollToTop();

        // Стиль можно переопределить переменной окружения (локальный файл или URL).
        var style = MapStyleLoader.Resolve(
            DarkThemeBox.IsChecked == true,
            Environment.GetEnvironmentVariable("WR_MAP_STYLE"));
        _controller = new NativeMapController(Dispatcher, style);
        _controller.Clicked += OnNativeClick;
        _controller.StyleLoaded += OnMapStyleLoaded;
        _controller.StatusChanged += status =>
        {
            if (!string.IsNullOrEmpty(status.Message))
            {
                Status(status.Message);
            }
            else if (StatusText.Text.StartsWith("Loading", StringComparison.OrdinalIgnoreCase)
                     || StatusText.Text.StartsWith("Загрузка", StringComparison.Ordinal))
            {
                Status("Карта загружена.");
            }
        };
        DarkThemeBox.Checked += OnThemeChanged;
        DarkThemeBox.Unchecked += OnThemeChanged;
        NativeMap.Controller = _controller;

        foreach (var box in new[] { HeightBox, WeightBox, SpeedBox, CountBox, HeadwayBox })
        {
            box.LostFocus += (_, _) => RecomputeIfReady();
        }

        // Процент обновляем сразу, а тяжёлый пересчёт — после отпускания слайдера
        // (для клавиатуры/клика по шкале — через 250 мс после последнего изменения).
        LoadSlider.ValueChanged += OnLoadSliderValueChanged;
        LoadSlider.AddHandler(
            System.Windows.Controls.Primitives.Thumb.DragCompletedEvent,
            new System.Windows.Controls.Primitives.DragCompletedEventHandler(OnLoadSliderDragCompleted));
        UpdateLoadValueText();

        NativeMap.Loaded += (_, _) =>
        {
            TryAutoLoadGraph();
            ApplyPointsFromArgs(Environment.GetCommandLineArgs());
            ApplyViewFromArgs(Environment.GetCommandLineArgs());
        };

        var cli = Environment.GetCommandLineArgs();
        if (cli.Length > 1 && File.Exists(cli[1]))
        {
            LoadGraphFile(cli[1], ParseBbox(cli));
            ApplyDemoRoute(cli);
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _controller.Start(VisualTreeHelper.GetDpi(this).DpiScaleX);
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_closed)
        {
            return;
        }

        e.Cancel = true;
        if (_closing)
        {
            return;
        }

        _closing = true;
        await _controller.DisposeAsync();
        _closed = true;
        Close();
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

        var minLat = double.MaxValue;
        var minLon = double.MaxValue;
        var maxLat = double.MinValue;
        var maxLon = double.MinValue;

        foreach (var id in route.Edges)
        {
            foreach (var point in _graph.Geometry(_graph.Edge(id)))
            {
                minLat = Math.Min(minLat, point.Lat);
                minLon = Math.Min(minLon, point.Lon);
                maxLat = Math.Max(maxLat, point.Lat);
                maxLon = Math.Max(maxLon, point.Lon);
            }
        }

        if (minLat > maxLat || minLon > maxLon)
        {
            return;
        }

        var padLat = Math.Max((maxLat - minLat) * 0.2, 0.003);
        var padLon = Math.Max((maxLon - minLon) * 0.2, 0.004);
        _controller.FitBounds(minLat - padLat, minLon - padLon, maxLat + padLat, maxLon + padLon);
        Diag($"зум к маршруту: {minLat:0.####},{minLon:0.####}..{maxLat:0.####},{maxLon:0.####}");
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
            InitialDirectory = AppContext.BaseDirectory,
        };

        if (dialog.ShowDialog() == true)
        {
            LoadGraphFile(dialog.FileName);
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
        _controller.SetView(center.Lat, center.Lon, zoom);
        Diag($"вид из аргументов: {center.Lat:0.####},{center.Lon:0.####} z{zoom}");
    }

    /// <summary>Поле ёмкости нужно только в соответствующем режиме.</summary>
    private void OnModeChanged(object sender, RoutedEventArgs e)
    {
        if (CapacityPanel is null)
        {
            return;
        }

        CapacityPanel.Visibility = ModeCapacity.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        NativeMap.Cursor = System.Windows.Input.Cursors.Cross;
    }

    /// <summary>Перезагружает граф только в пределах текущего вида: память падает до размера области.</summary>
    private async void OnLoadVisibleArea(object sender, RoutedEventArgs e)
    {
        if (_graph is null || _graphFile is null)
        {
            Status("Сначала загрузите граф.");
            return;
        }

        var visible = await _controller.GetVisibleBoundsAsync();
        if (visible is not { } area)
        {
            Status("Видимая область ещё не готова.");
            return;
        }

        var bounds = GraphBounds.FromCorners(
            area.Southwest.Latitude, area.Southwest.Longitude,
            area.Northeast.Latitude, area.Northeast.Longitude);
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
            _graphFile,
            _graphBounds);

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
            InitialDirectory = AppContext.BaseDirectory,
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

        if (state.GraphFile is not null && File.Exists(state.GraphFile))
        {
            var sameFile = _graph is not null && _graphFile is not null
                && string.Equals(Path.GetFullPath(state.GraphFile), Path.GetFullPath(_graphFile), StringComparison.OrdinalIgnoreCase);
            if (_graph is null || (sameFile && !Nullable.Equals(_graphBounds, state.Bounds)))
            {
                // Сценарий хранит границы среза: без них локальные id узлов/рёбер
                // применились бы к другому графу и маршрут мог бы пропасть.
                LoadGraphFile(state.GraphFile, state.Bounds);
            }
        }

        if (_graph is null)
        {
            MessageBox.Show("Сначала загрузите граф.", "Не удалось загрузить сценарий", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (state.Validate(_graph.NodeCount, _graph.EdgeCount) is { } invalid)
        {
            MessageBox.Show(invalid, "Сценарий не подходит к графу", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var mismatch = state.GraphFile is not null
                       && _graphFile is not null
                       && !string.Equals(Path.GetFileName(state.GraphFile), Path.GetFileName(_graphFile), StringComparison.OrdinalIgnoreCase);
        if (mismatch
            && MessageBox.Show(
                $"Сценарий собран для «{state.GraphFile}», а загружен «{_graphFile}». Номера участков могут не совпадать. Продолжить?",
                "Сценарий от другого графа",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        // Сначала убираем старые точки и результаты, чтобы изменение параметров
        // не запустило расчёт для прежнего сценария.
        _from = null;
        _to = null;
        DrawMarkers();
        ResetResults();
        ApplyVehicle(state.Vehicle);
        _suppressLoadRecompute = true;
        try
        {
            LoadSlider.Value = state.Load;
        }
        finally
        {
            _suppressLoadRecompute = false;
        }

        _blocked.Clear();
        foreach (var edge in state.Blocked)
        {
            _blocked.Add(edge.Value);
            if (_graph?.ReverseEdge(new EdgeId(edge.Value)) is { } blockedTwin)
            {
                _blocked.Add(blockedTwin.Value);
            }
        }

        _capacityOverrides.Clear();
        foreach (var (edge, capacity) in state.Capacity)
        {
            _capacityOverrides[edge.Value] = capacity;
            if (_graph?.ReverseEdge(new EdgeId(edge.Value)) is { } capacityTwin)
            {
                _capacityOverrides[capacityTwin.Value] = capacity;
            }
        }

        _from = state.From;
        _to = state.To;
        DrawBlocked();
        DrawCapacityOverrides();
        DrawMarkers();

        if (_from is not null && _to is not null)
        {
            ComputeRoute();
        }
        else
        {
            Status($"Сценарий загружен: {dialog.FileName}");
        }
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

        File.WriteAllText(dialog.FileName, Exporter.FlowToCsv(_graph, _lastFlow, BuildScenario()));
        Status($"Потоки сохранены: {dialog.FileName}");
    }

    /// <summary>Загружает граф из файла и готовит карту. Вынесено ради запуска из командной строки.</summary>
    public void LoadGraphFile(string path, GraphBounds? bounds = null)
    {
        try
        {
            _graph = GraphStore.Load(path, bounds);
            _graphFile = path;
            _graphBounds = bounds;
        }
        catch (CoreException error)
        {
            MessageBox.Show(error.Message, "Не удалось загрузить граф", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        LoadAddresses(path, bounds);
        _blocked.Clear();
        _capacityOverrides.Clear();
        _from = null;
        _to = null;
        _controller.SetGeoJson("wr-markers", GeoJsonBuilder.Empty);
        _controller.SetGeoJson("wr-blocked", GeoJsonBuilder.Empty);
        _controller.SetGeoJson("wr-capacity", GeoJsonBuilder.Empty);
        _controller.SetGeoJson("wr-capacity-labels", GeoJsonBuilder.Empty);
        CapacityText.Text = "Переопределений ёмкости: 0";
        BlockedText.Text = "Перекрытий: 0";
        ResetResults();

        BuildEdgeBoxes();
        FitToGraph();
        var area = bounds is null ? "весь граф" : "область";
        Status($"Загружен {area}: {_graph.NodeCount} узлов, {_graph.EdgeCount} рёбер. Выберите точку А на карте.");
        Diag($"память графа: {GC.GetTotalMemory(false) / (1024 * 1024):0} МБ, узлов {_graph.NodeCount}, рёбер {_graph.EdgeCount}");
        UpdateGraphChrome();
        Diag($"загружен граф: рёбер {_graph.EdgeCount}");
    }

    /// <summary>Индекс адресов лежит рядом с графом: moscow.graph.bin → moscow.graph.addresses.bin.</summary>
    private void LoadAddresses(string graphPath, GraphBounds? bounds)
    {
        _addresses = null;
        _addressSuggestions = Array.Empty<AddressEntry>();
        AddressPopup.IsOpen = false;
        AddressSuggestions.ItemsSource = null;
        _activeAddressBox = null;
        _suppressAddressTextChanged = true;
        AddressABox.Text = string.Empty;
        AddressBBox.Text = string.Empty;
        _suppressAddressTextChanged = false;
        try
        {
            var addressPath = AddressStore.PathForGraph(graphPath);
            if (!File.Exists(addressPath))
            {
                Diag($"адреса: файл не найден ({addressPath})");
                return;
            }

            IEnumerable<AddressEntry> entries = AddressStore.Load(addressPath);
            if (bounds is { } b)
            {
                entries = entries.Where(entry =>
                    entry.Position.Lat >= b.MinLat && entry.Position.Lat <= b.MaxLat &&
                    entry.Position.Lon >= b.MinLon && entry.Position.Lon <= b.MaxLon);
            }

            _addresses = new AddressIndex(entries);
            Diag($"адреса: {_addresses.Count} из {addressPath}");
        }
        catch (Exception error)
        {
            Diag($"адреса не загружены: {error.Message}");
        }
    }

    private void OnAddressGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBox box)
        {
            _activeAddressBox = box;
        }
    }

    private void OnAddressTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_suppressAddressTextChanged)
        {
            return;
        }

        if (sender is System.Windows.Controls.TextBox box)
        {
            _activeAddressBox = box;
        }

        _addressTimer.Stop();
        _addressTimer.Start();
    }

    private void RefreshAddressSuggestions()
    {
        var box = _activeAddressBox ?? AddressABox;
        var query = box.Text.Trim();
        if (_addresses is null || query.Length < 2)
        {
            CloseAddressPopup();
            return;
        }

        _addressSuggestions = _addresses.Search(query, 8);
        if (_addressSuggestions.Count == 0)
        {
            CloseAddressPopup();
            return;
        }

        AddressSuggestions.ItemsSource = _addressSuggestions.Select(entry => entry.Text).ToList();
        AddressSuggestions.SelectedIndex = -1;
        AddressPopup.PlacementTarget = box;
        AddressPopup.Width = Math.Max(box.ActualWidth, 300);
        AddressPopup.IsOpen = true;
    }

    private void CloseAddressPopup()
    {
        AddressPopup.IsOpen = false;
        _addressSuggestions = Array.Empty<AddressEntry>();
        AddressSuggestions.ItemsSource = null;
    }

    private void OnAddressKeyDown(object sender, KeyEventArgs e)
    {
        if (!AddressPopup.IsOpen || _addressSuggestions.Count == 0)
        {
            return;
        }

        if (e.Key == Key.Down)
        {
            AddressSuggestions.SelectedIndex = Math.Min(AddressSuggestions.SelectedIndex + 1, _addressSuggestions.Count - 1);
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            AddressSuggestions.SelectedIndex = Math.Max(AddressSuggestions.SelectedIndex - 1, 0);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            ChooseAddress(AddressSuggestions.SelectedIndex >= 0 ? AddressSuggestions.SelectedIndex : 0);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CloseAddressPopup();
            e.Handled = true;
        }
    }

    private void OnAddressSuggestionClick(object sender, MouseButtonEventArgs e)
    {
        if (AddressSuggestions.SelectedIndex >= 0)
        {
            ChooseAddress(AddressSuggestions.SelectedIndex);
        }
    }

    private void ChooseAddress(int index)
    {
        if (index < 0 || index >= _addressSuggestions.Count)
        {
            return;
        }

        var entry = _addressSuggestions[index];
        var box = _activeAddressBox ?? AddressABox;
        var isFirst = ReferenceEquals(box, AddressABox);
        CloseAddressPopup();

        if (_graph is null)
        {
            Status("Сначала загрузите граф.");
            return;
        }

        _suppressAddressTextChanged = true;
        box.Text = entry.Text;
        _suppressAddressTextChanged = false;

        var node = PathFinder.NearestNode(_graph, entry.Position);
        if (isFirst)
        {
            _from = node;
            ModeB.IsChecked = true;
        }
        else
        {
            _to = node;
        }

        DrawMarkers();
        ClearFlowResult();
        RecomputeIfReady();
        _controller.SetView(entry.Position.Lat, entry.Position.Lon, 16);
        Status($"Точка {(isFirst ? "А" : "Б")}: {entry.Text} (узел {node.Value}).");
        Diag($"адрес → точка {(isFirst ? "А" : "Б")}: {entry.Text} ({entry.Position.Lat:0.######},{entry.Position.Lon:0.######}), узел {node.Value}");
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

    /// <summary>Короткий клик по нативной карте: координаты уже переведены из пикселей.</summary>
    private void OnNativeClick(LatLng point)
    {
        if (_graph is null)
        {
            return;
        }

        var geo = GeoPoint.Create(point.Latitude, point.Longitude);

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
        var placingFirst = ModeA.IsChecked == true;
        var placeTarget = ModeB.IsChecked == true;
        if (placingFirst)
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
        Status($"Точка {(placingFirst ? "А" : "Б")}: узел {node.Value}. " +
               (_from is not null && _to is not null ? "Маршрут считается автоматически." : "Выберите вторую точку."));

        ClearFlowResult();
        RecomputeIfReady();

        if (placeTarget && _lastRoute is { } route)
        {
            FitToRoute(route);
        }
    }

    /// <summary>Стиль и слои MapLibre готовы — перерисовываем текущее состояние.</summary>
    private void OnMapStyleLoaded()
    {
        DrawBlocked();
        DrawCapacityOverrides();
        DrawMarkers();

        if (_lastFlow is { } flow)
        {
            DrawFlows(flow);
        }

        if (_lastRoute is { } route)
        {
            DrawRoute(route);
        }

        DrawBottleneck(_lastBottleneck);

        if (_themeSwitching)
        {
            _themeSwitching = false;
            return;
        }

        if (_lastRoute is { } fitted)
        {
            FitToRoute(fitted);
        }
        else if (_graph is not null)
        {
            FitToGraph();
        }
    }

    /// <summary>Переключатель тёмной/светлой темы: меняет стиль карты, слои пересоздаются.</summary>
    private void OnThemeChanged(object sender, RoutedEventArgs e)
    {
        if (_controller is null)
        {
            return;
        }

        var style = MapStyleLoader.Resolve(
            DarkThemeBox.IsChecked == true,
            Environment.GetEnvironmentVariable("WR_MAP_STYLE"));
        _themeSwitching = true;
        _controller.SetStyle(style);
        Status(DarkThemeBox.IsChecked == true ? "Тёмная тема." : "Светлая тема.");
    }

    /// <summary>Пересчитывает маршрут, когда заданы обе точки: отдельная кнопка не нужна.</summary>
    private void RecomputeIfReady()
    {
        if (_graph is not null)
        {
            ClearFlowResult();
        }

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
            if (file.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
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
        _lastRoute = route;
        DrawRoute(route);
        ShowRoute(route);
        var scenario = BuildScenario();
        var cost = BuildCostModel();
        ShowConvoy(scenario, cost, route);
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

        // Двусторонняя дорога — это два направленных ребра: перекрываем/открываем оба,
        // иначе встречное направление остаётся проезжим и маршрут не меняется.
        var ids = PhysicalEdges(best);
        var unblock = ids.Any(id => _blocked.Contains(id));
        foreach (var id in ids)
        {
            if (unblock)
            {
                _blocked.Remove(id);
            }
            else
            {
                _blocked.Add(id);
            }
        }

        DrawBlocked();
        ClearFlowResult();
        if (_from is not null && _to is not null)
        {
            ComputeRoute();
        }

        Status($"Перекрытий: {PhysicalCount(_blocked)}");
    }

    /// <summary>Направленные рёбра одной физической дороги: ребро и обратное к нему (если есть).</summary>
    private List<int> PhysicalEdges(int edgeId)
    {
        var ids = new List<int> { edgeId };
        if (_graph?.ReverseEdge(new EdgeId(edgeId)) is { } twin && twin.Value != edgeId)
        {
            ids.Add(twin.Value);
        }

        return ids;
    }

    /// <summary>Число физических участков (пара From→To и To→From считается одним).</summary>
    private int PhysicalCount(IEnumerable<int> edgeIds)
    {
        var keys = new HashSet<int>();
        foreach (var id in edgeIds)
        {
            var twin = _graph?.ReverseEdge(new EdgeId(id));
            keys.Add(twin is { } other ? Math.Min(id, other.Value) : id);
        }

        return keys.Count;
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
        var ids = PhysicalEdges(best);
        var unset = ids.All(id => _capacityOverrides.TryGetValue(id, out var value) && value == capacity);
        foreach (var id in ids)
        {
            if (unset)
            {
                _capacityOverrides.Remove(id);
            }
            else
            {
                _capacityOverrides[id] = capacity;
            }
        }

        DrawCapacityOverrides();
        ClearFlowResult();
        if (_from is not null && _to is not null)
        {
            ComputeRoute();
        }

        Status($"Переопределений ёмкости: {PhysicalCount(_capacityOverrides.Keys)}");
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

        var lines = new List<GeoPoint[]>();
        var labels = new List<string>();
        foreach (var (index, capacity) in _capacityOverrides)
        {
            var twin = _graph.ReverseEdge(new EdgeId(index));
            if (twin is { } other && index > other.Value)
            {
                continue;
            }

            var geometry = _graph.Geometry(_graph.Edge(new EdgeId(index)));
            if (geometry.Length < 2)
            {
                continue;
            }

            var points = geometry.ToArray();
            lines.Add(points);
            labels.Add(GeoJsonBuilder.PointFeature(
                points[points.Length / 2],
                $"{{\"label\":\"{capacity} авт/ч\"}}"));
        }

        _controller.SetGeoJson("wr-capacity", GeoJsonBuilder.LineCollection(lines));
        _controller.SetGeoJson("wr-capacity-labels", GeoJsonBuilder.Collection(labels));
        CapacityText.Text = $"Переопределений ёмкости: {PhysicalCount(_capacityOverrides.Keys)}";
    }

    private void DrawBlocked()
    {
        if (_graph is null)
        {
            return;
        }

        var lines = new List<GeoPoint[]>();
        foreach (var index in _blocked)
        {
            var geometry = _graph.Geometry(_graph.Edge(new EdgeId(index)));
            if (geometry.Length >= 2)
            {
                lines.Add(geometry.ToArray());
            }
        }

        _controller.SetGeoJson("wr-blocked", GeoJsonBuilder.LineCollection(lines));
        BlockedText.Text = $"Перекрытий: {PhysicalCount(_blocked)}";
    }

    private void DrawMarkers()
    {
        if (_graph is null)
        {
            return;
        }

        var features = new List<string>();

        if (_from is { } from)
        {
            features.Add(GeoJsonBuilder.PointFeature(_graph.Position(from), "{\"kind\":\"a\"}"));
        }

        if (_to is { } to)
        {
            features.Add(GeoJsonBuilder.PointFeature(_graph.Position(to), "{\"kind\":\"b\"}"));
        }

        _controller.SetGeoJson("wr-markers", GeoJsonBuilder.Collection(features));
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
        var cost = BuildCostModel();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var route = PathFinder.Shortest(_graph, scenario, cost, _from.Value, _to.Value);
        _lastRoute = route;
        Diag($"маршрут: {route?.EdgeCount ?? 0} участков за {watch.ElapsedMilliseconds} мс");

        if (route is null)
        {
            _controller.SetGeoJson("wr-route", GeoJsonBuilder.Empty);
            RouteTimeText.Text = "—";
            RouteDistanceText.Text = "маршрута нет";
            RouteSegmentsText.Text = string.Empty;
            ConvoyText.Text = string.Empty;
            DrawBottleneck(null);
            _lastAlternatives = Array.Empty<Route>();
            AlternativesList.ItemsSource = null;
            if (TryRetryOnWholeGraphAfterFailure())
            {
                return;
            }

            Status("Маршрут не найден: все варианты перекрыты или не проходят по габаритам.");
            return;
        }

        DrawRoute(route);
        ShowRoute(route);
        ShowConvoy(scenario, cost, route);
        ShowAlternatives(scenario, cost);
    }

    /// <summary>
    /// На срезе объезд мог оказаться за границей загруженной области. Предлагаем загрузить
    /// весь граф, перенеся точки, перекрытия и ёмкости по их географическому положению.
    /// </summary>
    private bool TryRetryOnWholeGraphAfterFailure()
    {
        if (_graphBounds is null || _graph is null || _graphFile is null || _from is null || _to is null)
        {
            return false;
        }

        var answer = MessageBox.Show(
            this,
            $"В загруженной области ({_graph.EdgeCount:N0} рёбер) маршрут не найден: ограничения перекрыли все пути внутри среза.\n\n" +
            "Загрузить весь граф и пересчитать с теми же точками?",
            "Маршрут не найден в срезе",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            return false;
        }

        var oldGraph = _graph;
        var fromPosition = oldGraph.Position(_from.Value);
        var toPosition = oldGraph.Position(_to.Value);
        var oldBlocked = _blocked.ToList();
        var oldCapacity = _capacityOverrides.ToList();

        LoadGraphFile(_graphFile);
        if (_graph is null)
        {
            return true;
        }

        _blocked.Clear();
        foreach (var id in oldBlocked)
        {
            foreach (var mapped in MapEdgesByIdentity(oldGraph, id))
            {
                _blocked.Add(mapped);
            }
        }

        _capacityOverrides.Clear();
        foreach (var (id, capacity) in oldCapacity)
        {
            foreach (var mapped in MapEdgesByIdentity(oldGraph, id))
            {
                _capacityOverrides[mapped] = capacity;
            }
        }

        _from = PathFinder.NearestNode(_graph, fromPosition);
        _to = PathFinder.NearestNode(_graph, toPosition);
        DrawBlocked();
        DrawCapacityOverrides();
        DrawMarkers();
        ComputeRoute();
        if (_lastRoute is { } route)
        {
            FitToRoute(route);
        }

        return true;
    }

    /// <summary>Находит в текущем графе рёбра, совпадающие с ребром старого графа по геометрии.</summary>
    private List<int> MapEdgesByIdentity(RoadGraph source, int edgeId)
    {
        var result = new List<int>();
        if (_graph is null)
        {
            return result;
        }

        var edge = source.Edge(new EdgeId(edgeId));
        var fromPosition = source.Position(edge.From);
        var toPosition = source.Position(edge.To);
        var from = PathFinder.NearestNode(_graph, fromPosition);
        var to = PathFinder.NearestNode(_graph, toPosition);
        if (GeoMath.DistanceMeters(_graph.Position(from), fromPosition) > 1.0
            || GeoMath.DistanceMeters(_graph.Position(to), toPosition) > 1.0)
        {
            return result;
        }

        foreach (var candidate in _graph.OutgoingEdges(from))
        {
            var other = _graph.Edge(new EdgeId(candidate));
            if (other.To == to
                && other.Class == edge.Class
                && other.Flags == edge.Flags
                && Math.Abs(other.Length.Value - edge.Length.Value) < 0.05)
            {
                result.Add(candidate);
            }
        }

        return result;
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
        _lastBottleneck = bottleneck;
        if (_graph is null || bottleneck is not { } b)
        {
            _controller.SetGeoJson("wr-bottleneck", GeoJsonBuilder.Empty);
            return;
        }

        var points = _graph.Geometry(_graph.Edge(b.Edge)).ToArray();
        _controller.SetGeoJson(
            "wr-bottleneck",
            points.Length >= 2 ? GeoJsonBuilder.LineCollection(new[] { points }) : GeoJsonBuilder.Empty);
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

        // На больших графах точный Yen требует поиска на каждое ребро маршрута;
        // используем штрафной поиск — три Дейкстры вместо десятков.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var fast = _graph.EdgeCount > 200_000;
        var count = _config.AlternativeRoutes;
        var routes = fast
            ? PathFinder.AlternativesByPenalty(_graph, scenario, cost, _from.Value, _to.Value, count, _config.AlternativePenaltyFactor)
            : PathFinder.Alternatives(_graph, scenario, cost, _from.Value, _to.Value, count);
        Diag($"альтернативы ({(fast ? "штрафной" : "Yen")}): {routes.Count} за {watch.ElapsedMilliseconds} мс");
        _lastAlternatives = routes;
        AlternativesList.ItemsSource = routes.Count > 0
            ? routes
                .Select((item, index) =>
                    $"{index + 1}. {item.Distance.Kilometers:0.00} км · {item.Time.Minutes:0} мин · {item.EdgeCount} уч.")
                .ToList()
            : new List<string> { "Других маршрутов не найдено." };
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

        var points = new List<GeoPoint>();
        foreach (var id in route.Edges)
        {
            var geometry = _graph.Geometry(_graph.Edge(id));
            foreach (var point in geometry)
            {
                if (points.Count == 0 || points[^1].Lat != point.Lat || points[^1].Lon != point.Lon)
                {
                    points.Add(point);
                }
            }
        }

        if (points.Count < 2)
        {
            return;
        }

        _controller.SetGeoJson("wr-route", GeoJsonBuilder.LineCollection(new[] { points }));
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
        var cost = BuildCostModel();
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

    /// <summary>Открывает краткую справку по приложению.</summary>
    private void OnOpenHelp(object sender, RoutedEventArgs e)
    {
        new HelpWindow { Owner = this }.ShowDialog();
    }

    /// <summary>Окно параметров расчёта; после сохранения пересчитываем маршрут и поток.</summary>
    private void OnOpenSettings(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(_config) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            ConfigStore.Save(dialog.Config, ConfigStore.DefaultPath);
        }
        catch (Exception error)
        {
            MessageBox.Show(
                this,
                $"Не удалось сохранить параметры: {error.Message}",
                "Параметры расчёта",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        _config = dialog.Config;
        var hadFlow = _lastFlow is not null;
        if (_graph is not null)
        {
            ClearFlowResult();
            if (_from is not null && _to is not null)
            {
                ComputeRoute();
                if (hadFlow && _graph.EdgeCount <= 100_000)
                {
                    OnFlow(this, new RoutedEventArgs());
                }
            }
        }

        Status("Параметры сохранены. Расчёт пересчитан.");
        Diag("параметры расчёта изменены и сохранены");
    }

    private CostModel BuildCostModel() =>
        _config.ToCostModel(Parse(SpeedBox.Text, 60));

    /// <summary>Числовое обозначение загруженности: процент и словесная оценка.</summary>
    private void UpdateLoadValueText()
    {
        var percent = (int)Math.Round(LoadSlider.Value * 100);
        var word = percent switch
        {
            0 => "свободно",
            <= 33 => "низкая",
            <= 66 => "средняя",
            < 100 => "высокая",
            _ => "максимальная",
        };
        LoadValueText.Text = $"{percent}% · {word}";
    }

    private void OnLoadSliderValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateLoadValueText();
        if (_suppressLoadRecompute)
        {
            return;
        }

        _loadTimer.Stop();
        _loadTimer.Start();
    }

    private void OnLoadSliderDragCompleted(
        object sender,
        System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        if (_suppressLoadRecompute)
        {
            return;
        }

        _loadTimer.Stop();
        RecomputeIfReady();
    }

    private SimulationConfig LoadStartupConfig()
    {
        try
        {
            return ConfigStore.Load(ConfigStore.DefaultPath);
        }
        catch (Exception error)
        {
            Status($"Конфиг не прочитан, используются значения по умолчанию: {error.Message}");
            return new SimulationConfig();
        }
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
            _controller.SetGeoJson("wr-flow", GeoJsonBuilder.Empty);
            return;
        }

        var maxFlow = Math.Max(1, solution.PerEdge.Values.Max(value => value.Value));
        var features = new List<string>(solution.PerEdge.Count);
        foreach (var (id, flow) in solution.PerEdge)
        {
            var geometry = _graph.Geometry(_graph.Edge(id));
            if (geometry.Length < 2)
            {
                continue;
            }

            var weight = ((double)flow.Value / maxFlow).ToString("0.###", CultureInfo.InvariantCulture);
            features.Add(GeoJsonBuilder.LineFeature(geometry.ToArray(), $"{{\"w\":{weight}}}"));
        }

        _controller.SetGeoJson("wr-flow", GeoJsonBuilder.Collection(features));
    }

    private void OnResetBlocked(object sender, RoutedEventArgs e)
    {
        _blocked.Clear();
        _capacityOverrides.Clear();
        DrawBlocked();
        DrawCapacityOverrides();
        ResetResults();
        if (_from is not null && _to is not null)
        {
            ComputeRoute();
        }

        Status("Перекрытия и ёмкости сброшены.");
    }

    private void FitToGraph()
    {
        if (_graph is null || _graph.NodeCount == 0)
        {
            return;
        }

        var minLat = double.MaxValue;
        var minLon = double.MaxValue;
        var maxLat = double.MinValue;
        var maxLon = double.MinValue;

        for (var i = 0; i < _graph.NodeCount; i++)
        {
            var position = _graph.Position(new NodeId(i));
            minLat = Math.Min(minLat, position.Lat);
            minLon = Math.Min(minLon, position.Lon);
            maxLat = Math.Max(maxLat, position.Lat);
            maxLon = Math.Max(maxLon, position.Lon);
        }

        _controller.FitBounds(minLat, minLon, maxLat, maxLon);
        Diag($"bbox: {minLat:0.####},{minLon:0.####}..{maxLat:0.####},{maxLon:0.####}");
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
        && double.IsFinite(value)
            ? value
            : fallback;

    /// <summary>Сбрасывает зависимые от сценария результаты: маршрут, варианты, поток.</summary>
    private void ResetResults()
    {
        _lastRoute = null;
        _lastFlow = null;
        _lastBottleneck = null;
        _lastAlternatives = Array.Empty<Route>();
        RouteTimeText.Text = "—";
        RouteDistanceText.Text = "задайте точки А и Б";
        RouteSegmentsText.Text = string.Empty;
        ConvoyText.Text = string.Empty;
        FlowText.Text = string.Empty;
        FlowList.ItemsSource = null;
        AlternativesList.ItemsSource = null;
        _controller.SetGeoJson("wr-route", GeoJsonBuilder.Empty);
        _controller.SetGeoJson("wr-bottleneck", GeoJsonBuilder.Empty);
        _controller.SetGeoJson("wr-flow", GeoJsonBuilder.Empty);
    }

    /// <summary>После изменения точек или сценария поток устаревает и убирается с карты.</summary>
    private void ClearFlowResult()
    {
        _lastFlow = null;
        FlowText.Text = string.Empty;
        FlowList.ItemsSource = null;
        _controller.SetGeoJson("wr-flow", GeoJsonBuilder.Empty);
    }

    /// <summary>Обновляет шапку и подсказку пустого состояния.</summary>
    private void UpdateGraphChrome()
    {
        GraphNameText.Text = _graph is null
            ? "граф не загружен"
            : $"{Path.GetFileName(_graphFile)} · {_graph.NodeCount:N0} узлов · {_graph.EdgeCount:N0} рёбер";
    }

    private void Status(string message) => StatusText.Text = message;
}
