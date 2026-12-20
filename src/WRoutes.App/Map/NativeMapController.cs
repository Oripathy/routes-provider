// A continuous map on the MapView's window. The controller attaches the first
// window to the map, and gives the map each later one. Everything else matches
// the Compose example in examples/compose and the browser example in
// examples/browser.
using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;
using Maplibre.NativeFfi;

namespace WRoutes.App.MapHost;

public readonly record struct MapStatus(string Message, bool Error = false);

// Every method runs on the UI thread. The binding calls the wakes and the event
// handler on its own threads, and they post their work here.
public sealed class NativeMapController : IAsyncDisposable
{
    private readonly string styleUrl;

    private readonly Dispatcher dispatcher;
    private RuntimeHandle? runtime;
    private MapHandle? map;
    private Task? attached;
    private bool failed;

    // The view's input moves the camera through the recognizer. Its clock
    // starts with the controller, and a timer ticks it when it asks for a
    // time rather than a frame.
    private GestureRecognizerHandle? gestures;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly DispatcherTimer tickTimer;

    // The view's latest window and its client size in pixels, and the window
    // that the map presents to.
    private nint window;
    private (int Width, int Height)? pixels;
    private nint target;

    // The size that the map last got.
    private LogicalSize? targetSize;

    // Target changes run one at a time, in the order the view reports them.
    private Task targets = Task.CompletedTask;

    // The map's release, once the controller is disposed.
    private Task? released;

    private bool layersReady;
    private bool overlaysStarted;
    private readonly Dictionary<string, string> pendingGeoJson = new();
    private (double Lat, double Lon, double Zoom)? pendingView;
    private (double South, double West, double North, double East)? pendingFit;

    // Whether the controller waits for WPF's next frame, to demand a frame of
    // the map or to tick the recognizer, and the last frame it handled.
    private bool rendering;
    private bool frameRequested;
    private bool ticksEachFrame;
    private TimeSpan lastFrame;

    public NativeMapController(Dispatcher dispatcher, string styleUrl)
    {
        this.dispatcher = dispatcher;
        this.styleUrl = styleUrl;
        tickTimer = new DispatcherTimer(DispatcherPriority.Input, dispatcher);
        tickTimer.Tick += (_, _) =>
        {
            tickTimer.Stop();
            Tick();
        };
    }

    // The map's scale factor, which it keeps for its life.
    public double Scale { get; private set; } = 1;

    public MapStatus Status { get; private set; } = new("");

    public event Action<MapStatus>? StatusChanged;

    /// <summary>Стиль загружен и наши слои созданы — можно передавать данные.</summary>
    public event Action? StyleLoaded;

    /// <summary>Короткий клик по карте (не перетаскивание).</summary>
    public event Action<LatLng>? Clicked;

    public async void Start(double scale)
    {
        Scale = scale;
        try
        {
            await StartAsync();
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    public void WindowCreated(nint window)
    {
        this.window = window;
        Retarget();
    }

    public void WindowResized(int width, int height)
    {
        // A collapsed view has no client area to present to.
        if (width <= 0 || height <= 0)
            return;
        pixels = (width, height);
        if (target != window)
            Retarget();
        // While a target change runs, it applies the new size when it finishes.
        else if (targets.IsCompleted)
            Resize();
    }

    // The view is destroying the window. The map must let go of it first, so
    // this blocks until the release completes. That can't deadlock: the map's
    // render worker thread completes the release, and it never waits for the
    // UI thread. The map keeps its tiles for the next window.
    public void WindowDestroying(nint window)
    {
        if (this.window == window)
            this.window = 0;
        if (target != window)
            return;
        target = 0;
        // Once disposed, the controller's release of the map also lets go of
        // the window.
        if (released is not null)
        {
            WaitFailure(released);
            return;
        }
        if (map is null || attached is null)
            return;
        // A target that is still attaching can't be released yet. One that
        // failed to attach has no target.
        if (WaitFailure(attached) is not null)
            return;
        // Rendering failed, and the frame results report it.
        if (WaitFailure(map.ReleaseTargetAsync()) is { } failure)
            Trace.TraceWarning($"Couldn't release the window: {failure}");
    }

    // Passes one of the view's inputs to the recognizer, and returns whether
    // it used the input.
    public bool Input(GestureInput input)
    {
        if (gestures is null)
            return false;
        var result = gestures.Handle(input, clock.Elapsed.TotalMilliseconds);
        ScheduleTick(result);
        return result.Handled;
    }

    // ---- Слои WRoutes поверх стиля подложки ---------------------------------

    private static readonly string[] OverlaySources =
    {
        "wr-route", "wr-blocked", "wr-capacity", "wr-capacity-labels", "wr-flow", "wr-bottleneck", "wr-markers",
    };

    private static readonly string[] OverlayLayers =
    {
        """{"id":"wr-blocked-line","type":"line","source":"wr-blocked","layout":{"line-cap":"round","line-join":"round"},"paint":{"line-color":"#DC3C3C","line-width":4}}""",
        """{"id":"wr-flow-line","type":"line","source":"wr-flow","layout":{"line-cap":"round","line-join":"round"},"paint":{"line-color":"#5AD7C8","line-opacity":0.8,"line-width":["interpolate",["linear"],["get","w"],0,1.5,1,6.5]}}""",
        """{"id":"wr-bottleneck-line","type":"line","source":"wr-bottleneck","layout":{"line-cap":"round","line-join":"round"},"paint":{"line-color":"#F0B428","line-width":8}}""",
        """{"id":"wr-route-casing","type":"line","source":"wr-route","layout":{"line-cap":"round","line-join":"round"},"paint":{"line-color":"#FFFFFF","line-width":7}}""",
        """{"id":"wr-route-line","type":"line","source":"wr-route","layout":{"line-cap":"round","line-join":"round"},"paint":{"line-color":"#3C96FF","line-width":4.5}}""",
        """{"id":"wr-capacity-line","type":"line","source":"wr-capacity","layout":{"line-cap":"butt","line-join":"round"},"paint":{"line-color":"#C878FF","line-width":6,"line-dasharray":[2,1.2]}}""",
        """{"id":"wr-capacity-label","type":"symbol","source":"wr-capacity-labels","layout":{"text-field":["get","label"],"text-font":["NotoSansRegular"],"text-size":13,"text-offset":[0,-1.1],"text-anchor":"bottom","text-allow-overlap":true,"text-ignore-placement":true},"paint":{"text-color":"#E6D4FF","text-halo-color":"#1A1020","text-halo-width":1.8}}""",
        """{"id":"wr-marker-a","type":"circle","source":"wr-markers","filter":["==",["get","kind"],"a"],"paint":{"circle-radius":8,"circle-color":"#46C85A","circle-stroke-color":"#000000","circle-stroke-width":1.5}}""",
        """{"id":"wr-marker-b","type":"circle","source":"wr-markers","filter":["==",["get","kind"],"b"],"paint":{"circle-radius":8,"circle-color":"#F0B428","circle-stroke-color":"#000000","circle-stroke-width":1.5}}""",
    };

    /// <summary>Создаёт наши источники и слои, затем отдаёт накопленные данные.</summary>
    private async Task InitializeOverlaysAsync()
    {
        var current = map;
        if (overlaysStarted || current is null)
        {
            return;
        }

        overlaysStarted = true;
        try
        {
            foreach (var sourceId in OverlaySources)
            {
                await current.AddStyleSourceJsonAsync(
                    sourceId,
                    "{\"type\":\"geojson\",\"data\":{\"type\":\"FeatureCollection\",\"features\":[]}}");
            }

            foreach (var layerJson in OverlayLayers)
            {
                await current.AddStyleLayerJsonAsync(layerJson);
            }

            layersReady = true;

            foreach (var (sourceId, geoJson) in pendingGeoJson)
            {
                await current.SetGeoJsonSourceDataAsync(sourceId, new JsonDocument.Text(geoJson));
            }

            pendingGeoJson.Clear();

            if (pendingView is { } view)
            {
                current.Discarding.UpdateCamera(new CameraUpdate
                {
                    Mode = CameraUpdateMode.Jump,
                    Camera = new CameraOptions { Center = new LatLng(view.Lat, view.Lon), Zoom = view.Zoom },
                });
                pendingView = null;
            }

            if (pendingFit is { } bounds)
            {
                await current.FitCameraAsync(
                    new CameraFitArea.Bounds(new LatLngBounds(
                        new LatLng(bounds.South, bounds.West),
                        new LatLng(bounds.North, bounds.East))),
                    new CameraFitUpdate
                    {
                        Mode = CameraUpdateMode.Jump,
                        Fit = new CameraFitOptions { Margin = new EdgeInsets(24, 24, 24, 24), MaxZoom = 17.5 },
                    });
                pendingFit = null;
            }

            StyleLoaded?.Invoke();
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    /// <summary>Геометрия наложения (GeoJSON FeatureCollection) для источника wr-*.</summary>
    public void SetGeoJson(string sourceId, string geoJson)
    {
        var current = map;
        if (current is null || !layersReady)
        {
            pendingGeoJson[sourceId] = geoJson;
            return;
        }

        _ = PublishGeoJsonAsync(current, sourceId, geoJson);
    }

    /// <summary>Меняет стиль карты (тёмная/светлая тема) и заново создаёт наши слои.</summary>
    public void SetStyle(string style)
    {
        var current = map;
        if (current is null)
        {
            return;
        }

        overlaysStarted = false;
        layersReady = false;
        try
        {
            current.Discarding.SetStyle(style.TrimStart().StartsWith('{')
                ? new JsonDocument.Text(style)
                : new JsonDocument.Url(style));
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    private async Task PublishGeoJsonAsync(MapHandle current, string sourceId, string geoJson)
    {
        try
        {
            await current.SetGeoJsonSourceDataAsync(sourceId, new JsonDocument.Text(geoJson));
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    public void SetView(double latitude, double longitude, double zoom)
    {
        var current = map;
        if (current is null)
        {
            pendingView = (latitude, longitude, zoom);
            return;
        }

        try
        {
            current.Discarding.UpdateCamera(new CameraUpdate
            {
                Mode = CameraUpdateMode.Jump,
                Camera = new CameraOptions { Center = new LatLng(latitude, longitude), Zoom = zoom },
            });
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    public async Task<LatLngBounds?> GetVisibleBoundsAsync()
    {
        var current = map;
        if (current is null)
        {
            return null;
        }

        try
        {
            return await current.LatLngBoundsForCameraAsync(new CameraOptions());
        }
        catch (Exception error)
        {
            Fail(error);
            return null;
        }
    }

    public void FitBounds(double south, double west, double north, double east)
    {
        var current = map;
        if (current is null || !layersReady)
        {
            pendingFit = (south, west, north, east);
            return;
        }

        _ = FitBoundsAsync(current, south, west, north, east);
    }

    private async Task FitBoundsAsync(MapHandle current, double south, double west, double north, double east)
    {
        try
        {
            await current.FitCameraAsync(
                new CameraFitArea.Bounds(new LatLngBounds(new LatLng(south, west), new LatLng(north, east))),
                new CameraFitUpdate
                {
                    Mode = CameraUpdateMode.Jump,
                    Fit = new CameraFitOptions { Margin = new EdgeInsets(24, 24, 24, 24), MaxZoom = 17.5 },
                });
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    /// <summary>Короткий клик по карте: логические пиксели → координаты.</summary>
    public void OnClick(ScreenPoint point)
    {
        var current = map;
        if (current is null)
        {
            return;
        }

        try
        {
            var latLngs = current.LatLngsForPixels(null, new[] { point }, true);
            if (latLngs.Length > 0)
            {
                Clicked?.Invoke(latLngs[0]);
            }
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    public async ValueTask DisposeAsync()
    {
        var map = this.map;
        var runtime = this.runtime;
        this.attached = null;
        this.map = null;
        this.runtime = null;
        gestures?.Dispose();
        gestures = null;
        tickTimer.Stop();
        if (rendering)
        {
            CompositionTarget.Rendering -= OnRendering;
            rendering = false;
        }
        try
        {
            released = map?.ReleaseAsync() ?? Task.CompletedTask;
            await released;
            if (runtime is not null)
                await runtime.ReleaseAsync();
        }
        catch (MaplibreException error)
        {
            Trace.TraceWarning($"Couldn't release the map: {error}");
        }
    }

    private async Task StartAsync()
    {
        var runtime = RuntimeHandle.Create();
        this.runtime = runtime;
        var size = LogicalSize() ?? new LogicalSize(1, 1);
        var map = runtime.CreateMap(
            new MapCreateOptions
            {
                InitialExtent = new LogicalExtent(size.Width, size.Height, Scale),
                MapMode = MapMode.Continuous,
                EventMask =
                    RuntimeEventFlag.MapStyleLoaded
                    | RuntimeEventFlag.MapLoadingFailed
                    | RuntimeEventFlag.MapRenderError,
            }
        );
        this.map = map;
        runtime.Discarding.SetEventHandler(
            new RuntimeEventHandler(events => dispatcher.InvokeAsync(() => OnEvents(map, events)))
        );
        await map.Ready;
        // The window closed while the map started.
        if (this.map != map)
            return;
        gestures = map.GestureRecognizerCreate();
        map.Discarding.UpdateCamera(
            new CameraUpdate
            {
                Mode = CameraUpdateMode.Jump,
                Camera = new CameraOptions
                {
                    Center = new LatLng(56.01, 92.87),
                    Zoom = 11,
                },
            }
        );
        map.Discarding.SetStyle(styleUrl.TrimStart().StartsWith('{')
            ? new JsonDocument.Text(styleUrl)
            : new JsonDocument.Url(styleUrl));
        ShowStatus("Загрузка стиля…");
        Retarget();
    }

    private void OnEvents(MapHandle map, RuntimeEvent[] events)
    {
        foreach (var e in events)
        {
            if (e.Source != map.Id)
                continue;
            switch (e.Type)
            {
                case RuntimeEventType.MapStyleLoaded:
                    ShowStatus("");
                    _ = InitializeOverlaysAsync();
                    break;
                case RuntimeEventType.MapLoadingFailed:
                case RuntimeEventType.MapRenderError:
                    Fail(new MapException(e.Message));
                    break;
            }
        }
    }

    // Gives the map the view's latest window, attaching a target first if
    // there is none.
    private void Retarget() => targets = RetargetAfter(targets);

    private async Task RetargetAfter(Task previous)
    {
        await previous;
        try
        {
            await ApplyTarget();
            Resize();
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    private async Task ApplyTarget()
    {
        // The view can report its window before the map is ready to take a
        // target.
        var map = this.map;
        if (map is null)
            return;
        await map.Ready;
        if (this.map != map)
            return;
        var window = this.window;
        if (window == 0 || LogicalSize() is not { } size || window == target)
            return;
        target = window;
        var pointer = NativePointer.FromBorrowedAddress(window);
        if (attached is null)
        {
            attached = map.AttachTargetAsync(
                new RenderTarget.Win32Window(new Win32WindowTarget(size, pointer)),
                device: null,
                new RenderAttachOptions
                {
                    Driver = RenderDriverKind.CoreWorker,
                    RedrawWake = new Wake(() => dispatcher.InvokeAsync(RequestFrame)),
                    FrameWake = new Wake(() => dispatcher.InvokeAsync(DrainFrameResults)),
                }
            );
            await attached;
        }
        else
        {
            await map.SetTargetAsync(
                new RenderTarget.Win32Window(new Win32WindowTarget(size, pointer))
            );
        }
        targetSize = size;
        // The map may have asked for frames while the target attached.
        RequestFrame();
    }

    // Gives the map the view's latest size.
    private void Resize()
    {
        if (
            map is null
            || attached is null
            || target == 0
            || LogicalSize() is not { } size
            || size == targetSize
        )
            return;
        targetSize = size;
        try
        {
            map.Discarding.Resize(new LogicalExtent(size.Width, size.Height, Scale));
        }
        catch (MaplibreException error)
        {
            Fail(error);
        }
    }

    // Ticks the recognizer when it asks: at WPF's next frame, or at a time.
    private void ScheduleTick(GestureResult result)
    {
        ticksEachFrame = result.NextTick == GestureNextTick.Frame;
        if (ticksEachFrame)
            WaitForFrame();
        tickTimer.Stop();
        if (result.NextTick == GestureNextTick.At)
        {
            var delay = result.NextTickMs - clock.Elapsed.TotalMilliseconds;
            tickTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(0, delay));
            tickTimer.Start();
        }
    }

    private void Tick()
    {
        if (gestures is not null)
            ScheduleTick(gestures.Handle(new GestureInput.Tick(), clock.Elapsed.TotalMilliseconds));
    }

    // Demands a frame at WPF's next frame. The map can't pace its frames
    // on Windows, but the desktop compositor paces WPF's to the display.
    private void RequestFrame()
    {
        if (attached is not { IsCompletedSuccessfully: true })
            return;
        frameRequested = true;
        WaitForFrame();
    }

    // WPF renders frames only while something subscribes, so an idle map costs
    // nothing.
    private void WaitForFrame()
    {
        if (rendering)
            return;
        rendering = true;
        CompositionTarget.Rendering += OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        // WPF can raise the event more than once in a frame, so the controller
        // waits for a frame it hasn't handled.
        var frame = ((RenderingEventArgs)e).RenderingTime;
        if (frame == lastFrame)
            return;
        lastFrame = frame;
        // The tick moves the camera before the demand, which shows the move.
        if (ticksEachFrame)
            Tick();
        if (frameRequested)
        {
            frameRequested = false;
            try
            {
                map?.DemandFrame(new FrameDemand());
            }
            catch (MaplibreException error)
            {
                Fail(error);
            }
        }
        if (!ticksEachFrame)
        {
            CompositionTarget.Rendering -= OnRendering;
            rendering = false;
        }
    }

    private void DrainFrameResults()
    {
        if (map is null || attached is null)
            return;
        var results = map.DrainFrameResults();
        if (results.Any(result => result.Disposition == RenderResult.Failed))
            Fail(new MapException($"The map failed to render a frame: {map.GetRenderFailure()}"));
    }

    private LogicalSize? LogicalSize() =>
        pixels is var (width, height)
            ? new LogicalSize(
                (uint)Math.Max(1, Math.Round(width / Scale)),
                (uint)Math.Max(1, Math.Round(height / Scale))
            )
            : null;

    // Once the controller shows an error, later progress doesn't replace it.
    private void ShowStatus(string message)
    {
        if (failed)
            return;
        Status = new MapStatus(message);
        StatusChanged?.Invoke(Status);
    }

    private void Fail(Exception error)
    {
        Trace.TraceError($"The map failed: {error}");
        if (failed)
            return;
        failed = true;
        Status = new MapStatus(error.Message, Error: true);
        StatusChanged?.Invoke(Status);
    }

    // Blocks the calling thread until the task completes, and returns its
    // failure.
    private static Exception? WaitFailure(Task task)
    {
        try
        {
            task.GetAwaiter().GetResult();
            return null;
        }
        catch (Exception error)
        {
            return error;
        }
    }
}

internal sealed class MapException(string message) : Exception(message);
