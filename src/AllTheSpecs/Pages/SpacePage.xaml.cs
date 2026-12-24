using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using AllTheSpecs.Services;

namespace AllTheSpecs.Pages;

public sealed record SpaceItem(string Name, string Path, long Size, double Percent, FolderNode? Folder)
{
    public string Kind => Folder is null ? "File" : "Thư mục";
    public string SizeText => Format.Memory((ulong)Size);
}

public sealed class SpaceModel : Observable
{
    private const int MaxItems = 1000;

    public List<string> Drives { get; } = [.. DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady).Select(d => d.Name)];
    public string? Drive { get; set => Set(ref field, value); }
    public bool Idle { get; set { Set(ref field, value); Raise(nameof(ButtonText)); } } = true;
    public string ButtonText => Idle ? "Quét" : "Dừng";
    public string Status { get; set => Set(ref field, value); } = "Chỉ xem, không xóa gì. Ổ nhiều file có thể mất vài phút.";
    public FolderNode? Current { get; private set; }
    public bool CanGoUp => Current?.Parent is not null;
    public string Location => Current is null ? "Chưa quét" : $"{Current.Path}  ·  {Format.Memory((ulong)Current.Size)}";
    public List<SpaceItem> Items { get; private set => Set(ref field, value); } = [];
    public List<SpaceItem> TopFiles { get; set => Set(ref field, value); } = [];

    public void Open(FolderNode? folder)
    {
        Current = folder;
        double whole = Math.Max(1, folder?.Size ?? 1);
        Items = folder is null ? [] :
        [
            .. folder.Children.Select(c => new SpaceItem(c.Name, c.Path, c.Size, 100 * c.Size / whole, c))
                .Concat(SpaceScanner.FilesIn(folder.Path).Select(f => new SpaceItem(Path.GetFileName(f.Path), f.Path, f.Size, 100 * f.Size / whole, null)))
                .OrderByDescending(i => i.Size).Take(MaxItems)
        ];
        Raise(nameof(Location));
        Raise(nameof(CanGoUp));
    }
}

public partial class SpacePage : UserControl
{
    private readonly SpaceModel _model = new();
    private CancellationTokenSource? _stop;

    public SpacePage()
    {
        InitializeComponent();
        _model.Drive = _model.Drives.FirstOrDefault();
        DataContext = _model;
    }

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (_stop is not null) { _stop.Cancel(); return; }
        if (_model.Drive is not { } drive) return;
        using var stop = _stop = new();
        _model.Idle = false;
        _model.Open(null);
        _model.TopFiles = [];
        var scanner = new SpaceScanner(stop.Token);
        var clock = Stopwatch.StartNew();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background,
            (_, _) => _model.Status = $"Đang quét… {scanner.Files:N0} file", Dispatcher);
        try
        {
            var root = await Task.Run(() => scanner.Scan(drive));
            timer.Stop();
            _model.Open(root);
            _model.TopFiles = [.. scanner.TopFiles.Select(f => new SpaceItem(Path.GetFileName(f.Path), f.Path, f.Size, 0, null))];
            string denied = scanner.Denied == 0 ? "" : $", {scanner.Denied:N0} thư mục không có quyền đọc";
            _model.Status = $"{scanner.Files:N0} file trong {clock.Elapsed.TotalSeconds:0.0} giây{denied}";
        }
        // Parallel loops wrap a cancellation when several branches stop at once.
        catch (Exception ex) when (stop.IsCancellationRequested && ex is OperationCanceledException or AggregateException) { _model.Status = "Đã dừng"; }
        finally { timer.Stop(); _stop = null; _model.Idle = true; }
    }

    private void Up_Click(object sender, RoutedEventArgs e) => _model.Open(_model.Current?.Parent);

    private void Folder_DoubleClick(object sender, MouseButtonEventArgs e) => EnterFolder();

    private void Folder_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { EnterFolder(); e.Handled = true; }
        else if (e.Key == Key.Back && _model.CanGoUp) { _model.Open(_model.Current!.Parent); e.Handled = true; }
    }

    private void EnterFolder()
    {
        if (FolderGrid.SelectedItem is SpaceItem { Folder: { } folder }) _model.Open(folder);
    }

    private void File_DoubleClick(object sender, MouseButtonEventArgs e) => Reveal(FileGrid.SelectedItem);
    private void ShowFile_Click(object sender, RoutedEventArgs e) => Reveal(FileGrid.SelectedItem);
    private void ShowFolderItem_Click(object sender, RoutedEventArgs e) => Reveal(FolderGrid.SelectedItem);

    private static void Reveal(object? item)
    {
        if (item is SpaceItem i) Process.Start("explorer.exe", $"/select,\"{i.Path}\"");
    }
}
