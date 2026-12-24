using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AllTheSpecs.Services;

namespace AllTheSpecs.Pages;

public sealed class BenchRow(BenchTest test) : Observable
{
    public BenchTest Test { get; } = test;
    public string Read { get; private set => Set(ref field, value); } = "—";
    public string ReadOps { get; private set => Set(ref field, value); } = " ";
    public string Write { get; private set => Set(ref field, value); } = "—";
    public string WriteOps { get; private set => Set(ref field, value); } = " ";

    public void Show(bool write, double speed)
    {
        string text = $"{speed:N0} MB/s", ops = Test.Random ? $"{speed * 1e6 / Test.Block:N0} IOPS" : " ";
        if (speed < 100) text = $"{speed:N1} MB/s";
        if (write) (Write, WriteOps) = (text, ops);
        else (Read, ReadOps) = (text, ops);
    }

    public void Clear() => (Read, ReadOps, Write, WriteOps) = ("—", " ", "—", " ");
}

public sealed class BenchmarkModel : Observable
{
    public List<BenchRow> Rows { get; } = [.. DiskBenchmark.Tests.Select(t => new BenchRow(t))];
    public List<string> Drives { get; } = [.. DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady).Select(d => d.Name)];
    public string? Drive { get; set => Set(ref field, value); }
    public bool Idle { get; set { Set(ref field, value); Raise(nameof(ButtonText)); } } = true;
    public string ButtonText => Idle ? "Bắt đầu đo" : "Dừng";
    public string Status { get; set => Set(ref field, value); } = "";
}

public partial class BenchmarkPage : UserControl
{
    private readonly BenchmarkModel _model = new();
    private CancellationTokenSource? _stop;

    public BenchmarkPage()
    {
        InitializeComponent();
        _model.Drive = _model.Drives.FirstOrDefault();
        DataContext = _model;
        // The temporary file goes away with the process, but stop early so that closing is quick.
        Application.Current.Exit += (_, _) => _stop?.Cancel();
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_stop is not null) { _stop.Cancel(); return; }
        if (_model.Drive is not { } drive) return;
        foreach (var row in _model.Rows) row.Clear();
        using var stop = _stop = new();
        _model.Idle = false;
        _model.Status = "Đang tạo file tạm…";
        int done = 0;
        var progress = new Progress<(BenchTest Test, bool Write, double Speed)>(r =>
        {
            _model.Rows.First(row => row.Test == r.Test).Show(r.Write, r.Speed);
            if (++done < _model.Rows.Count * 2) _model.Status = $"Đang đo: {done} / {_model.Rows.Count * 2}";
            else _model.Status = $"Đã đo xong ổ {drive} lúc {DateTime.Now:HH:mm}";
        });
        try
        {
            await Task.Run(() => DiskBenchmark.RunAsync(drive, DiskBenchmark.FileSize, TimeSpan.FromSeconds(4),
                (test, write, speed) => ((IProgress<(BenchTest, bool, double)>)progress).Report((test, write, speed)), stop.Token));
        }
        catch (OperationCanceledException) { _model.Status = "Đã dừng"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception) { _model.Status = $"Không đo được: {ex.Message}"; }
        finally { _stop = null; _model.Idle = true; }
    }
}
