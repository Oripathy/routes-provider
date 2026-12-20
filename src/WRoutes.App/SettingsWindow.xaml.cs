using System.Globalization;
using System.Windows;
using WRoutes.Core.Config;

namespace WRoutes.App;

/// <summary>Окно редактирования параметров расчёта (WRoutes.config.json).</summary>
public partial class SettingsWindow : Window
{
    public SettingsWindow(SimulationConfig current)
    {
        InitializeComponent();
        Config = current.Clone();
        SignalDelayBox.Text = Format(Config.SignalDelaySeconds);
        TurnStraightBox.Text = Format(Config.TurnStraightSeconds);
        TurnRightBox.Text = Format(Config.TurnRightSeconds);
        TurnLeftBox.Text = Format(Config.TurnLeftSeconds);
        TurnUturnBox.Text = Format(Config.TurnUturnSeconds);
        LoadFactorBox.Text = Format(Config.LoadFactor);
        MinimumSpeedBox.Text = Format(Config.MinimumSpeedKph);
        HeightClearanceBox.Text = Format(Config.HeightClearanceMeters);
        AlternativeRoutesBox.Text = Config.AlternativeRoutes.ToString(CultureInfo.InvariantCulture);
        PenaltyFactorBox.Text = Format(Config.AlternativePenaltyFactor);
        ConfigPathText.Text = "Файл: " + ConfigStore.DefaultPath;
    }

    public SimulationConfig Config { get; private set; }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        try
        {
            var next = new SimulationConfig
            {
                SignalDelaySeconds = ParseDouble(SignalDelayBox.Text, "Задержка светофора"),
                TurnStraightSeconds = ParseDouble(TurnStraightBox.Text, "Прямой проезд"),
                TurnRightSeconds = ParseDouble(TurnRightBox.Text, "Правый поворот"),
                TurnLeftSeconds = ParseDouble(TurnLeftBox.Text, "Левый поворот"),
                TurnUturnSeconds = ParseDouble(TurnUturnBox.Text, "Разворот"),
                LoadFactor = ParseDouble(LoadFactorBox.Text, "Влияние загруженности"),
                MinimumSpeedKph = ParseDouble(MinimumSpeedBox.Text, "Минимальная скорость"),
                HeightClearanceMeters = ParseDouble(HeightClearanceBox.Text, "Запас по высоте"),
                AlternativeRoutes = ParseInt(AlternativeRoutesBox.Text, "Число вариантов маршрута"),
                AlternativePenaltyFactor = ParseDouble(PenaltyFactorBox.Text, "Штраф альтернатив"),
            };
            next.Validate();
            Config = next;
            DialogResult = true;
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, "Проверьте параметры", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private static double ParseDouble(string text, string name)
    {
        if (!double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            || !double.IsFinite(value))
        {
            throw new FormatException($"{name}: введите число");
        }

        return value;
    }

    private static int ParseInt(string text, string name)
    {
        if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            throw new FormatException($"{name}: введите целое число");
        }

        return value;
    }

    private static string Format(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
