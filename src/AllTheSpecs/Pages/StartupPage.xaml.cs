using System.Diagnostics;
using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using AllTheSpecs.Services;

namespace AllTheSpecs.Pages;

public sealed class StartupModel : Observable
{
    public List<StartupApp> Apps { get; private set => Set(ref field, value); } = [];
    public string Status { get; set => Set(ref field, value); } = "";

    public void Load()
    {
        Apps = StartupApps.Read();
        Status = $"{Apps.Count(a => a.Enabled)} trên {Apps.Count} app đang tự chạy." +
            (Apps.Any(a => !a.CanChange) ? " Cần quyền admin để đổi app của mọi người dùng." : "");
    }
}

public partial class StartupPage : UserControl
{
    private readonly StartupModel _model = new();

    public StartupPage()
    {
        InitializeComponent();
        DataContext = _model;
        IsVisibleChanged += (_, _) => { if (IsVisible) _model.Load(); };
    }

    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: StartupApp app }) return;
        try
        {
            StartupApps.SetEnabled(app, !app.Enabled);
            _model.Load();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            _model.Load(); // puts the check mark back
            _model.Status = $"Không đổi được {app.Name}: {ex.Message}";
        }
    }

    private void Reload_Click(object sender, RoutedEventArgs e) => _model.Load();

    private void OpenSettings_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });
}
