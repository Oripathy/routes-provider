using System.Windows;

namespace WRoutes.App;

/// <summary>Краткая справка по управлению приложением и параметрам расчёта.</summary>
public partial class HelpWindow : Window
{
    public HelpWindow()
    {
        InitializeComponent();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
