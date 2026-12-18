using System.ComponentModel;
using System.Windows;
using System.Windows.Media;

namespace WRoutes.App.MapHost;

/// <summary>Отдельное окно для проверки нативного рендера (запуск с --native-probe).</summary>
public partial class MapProbeWindow : Window
{
    private readonly NativeMapController _controller;
    private bool _closing;
    private bool _closed;

    public MapProbeWindow()
    {
        InitializeComponent();
        _controller = new NativeMapController(
            Dispatcher,
            "https://tiles.openfreemap.org/styles/liberty");
        _controller.StatusChanged += status =>
            Dispatcher.InvokeAsync(() =>
            {
                StatusText.Text = string.IsNullOrEmpty(status.Message)
                    ? "Карта загружена."
                    : status.Message;
            });
        Map.Controller = _controller;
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
}
