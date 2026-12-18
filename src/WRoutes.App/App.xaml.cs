using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace WRoutes.App;

/// <summary>Точка входа приложения. Пишет фатальные ошибки в файл: окно может не показать их.</summary>
public partial class App : Application
{
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WRoutes",
        "startup.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log(args.ExceptionObject as Exception);
        Log(new Exception("startup ok"));

        Window window = e.Args.Contains("--native-probe")
            ? new MapHost.MapProbeWindow()
            : new MainWindow();
        MainWindow = window;
        window.Show();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log(e.Exception);
        MessageBox.Show(e.Exception.Message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    private static void Log(Exception? error)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(
                LogPath,
                $"{DateTime.Now:O} {error?.GetType().Name}: {error?.Message}{Environment.NewLine}{error?.StackTrace}{Environment.NewLine}");
        }
        catch
        {
            // лог не должен ронять приложение
        }
    }
}
