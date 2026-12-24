using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AllTheSpecs.Services;
using Microsoft.Win32;

namespace AllTheSpecs;

public partial class MainWindow : Window
{
    private readonly MainViewModel _model = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly TrayIcon _tray;
    private readonly Task _workers;
    private bool _trayHintShown;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _model;
        Nav.SelectedIndex = 0;
        _tray = new TrayIcon(ShowFromTray, Close);
        _model.Alert += (title, text) => _tray.Notify(title, text, warning: true);
        // Separate loops, so that a slow or stuck source cannot hold back the others.
        _workers = Task.WhenAll(
            Task.Run(() => Dispatch(HardwareInfo.Read(), _model.SetHardware)),
            Task.Run(SensorLoop),
            Task.Run(DiskLoop));
    }

    private void Dispatch<T>(T data, Action<T> apply) => Dispatcher.BeginInvoke(() => apply(data));

    private async Task DiskLoop()
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
            do
            {
                try { Dispatch(DiskReader.Read(), _model.ApplyDisks); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    Dispatch($"Lỗi đọc ổ cứng: {e.Message}", text => _model.Status = text);
                }
            } while (await timer.WaitForNextTickAsync(_stop.Token));
        }
        catch (OperationCanceledException) { }
    }

    private async Task SensorLoop()
    {
        try
        {
            using var service = new SensorService();
            service.Open();
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            do Dispatch(service.Read(), ApplySensors);
            while (await timer.WaitForNextTickAsync(_stop.Token));
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Dispatch($"Lỗi đọc cảm biến: {e.Message}", text => _model.Status = text);
        }
    }

    private void ApplySensors(List<SensorReading> sensors)
    {
        if (_stop.IsCancellationRequested) return; // the tray icon is already gone
        _model.ApplySensors(sensors);
        _tray.Update(_model.Now, _model.Settings.CpuLimit);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState != WindowState.Minimized || !_model.Settings.MinimizeToTray) return;
        Hide();
        if (_trayHintShown) return;
        _trayHintShown = true;
        _tray.Notify("All The Specs vẫn đang chạy", "Bấm vào icon ở khay hệ thống để mở lại.", warning: false);
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        _model.Settings.Save();
        _stop.Cancel();
        _tray.Dispose();
        Task.WaitAny([_workers], TimeSpan.FromSeconds(3)); // let the library release its driver
    }

    private void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Nav) return;
        for (int i = 0; i < Pages.Children.Count; i++)
            Pages.Children[i].Visibility = i == Nav.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
        _model.RefreshHealth();
    }

    private void ResetRanges_Click(object sender, RoutedEventArgs e) => _model.ResetRanges();

    private void RefreshHealth_Click(object sender, RoutedEventArgs e) => _model.RefreshHealth();

    private void SaveReport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "Trang web (*.html)|*.html", FileName = $"Bao-cao-may-{DateTime.Now:yyyy-MM-dd}.html" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, Report.Html(_model.HealthInput));
            _model.ReportStatus = $"Đã lưu: {dialog.FileName}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _model.ReportStatus = $"Không lưu được: {ex.Message}"; }
    }

    private void TestAlert_Click(object sender, RoutedEventArgs e) =>
        _tray.Notify("Thử thông báo", "Cảnh báo nhiệt độ sẽ hiện như thế này.", warning: true);

    private void Elevate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" });
            Close();
        }
        catch (Win32Exception) { } // the user said no to the Windows prompt
    }
}
