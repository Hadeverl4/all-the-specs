using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using AllTheSpecs.Services;

namespace AllTheSpecs.Pages;

public sealed class KeyboardModel : Observable
{
    private const int Extended = 0x100, Escape = 0x01, EscapesToStop = 3;
    private readonly Dictionary<int, KeyCap> _byCode;
    private int _escapes;

    public KeyboardModel()
    {
        Keys = KeyboardLayout.Create();
        _byCode = Keys.ToDictionary(k => k.ScanCode);
    }

    public List<KeyCap> Keys { get; }
    public bool Running { get; private set { Set(ref field, value); Raise(nameof(ButtonText)); } }
    public string ButtonText => Running ? "Dừng" : "Bắt đầu test";
    public string Status { get; private set => Set(ref field, value); } = "Bấm Bắt đầu rồi gõ từng phím. Phím nhận được sẽ chuyển xanh.";

    public void Start()
    {
        foreach (var key in Keys) key.Down = key.Tested = false;
        _escapes = 0;
        Running = true;
        ShowCount();
    }

    public void Stop()
    {
        if (!Running) return;
        Running = false;
        foreach (var key in Keys) key.Down = false;
    }

    public void Press(int scanCode, bool down)
    {
        // Some keyboards flag the right Shift as extended and some do not.
        if (!_byCode.TryGetValue(scanCode, out var key) && !_byCode.TryGetValue(scanCode & ~Extended, out key))
        {
            if (down) Status = $"Nhận được phím lạ, mã {scanCode:X}. Phím này không có trên hình.";
            return;
        }
        bool repeat = down && key.Down;
        key.Down = down;
        key.Tested = true; // also on release: Print Screen sends nothing else
        ShowCount();
        if (!down || repeat) return;
        _escapes = scanCode == Escape ? _escapes + 1 : 0;
        if (_escapes >= EscapesToStop) Stop();
    }

    private void ShowCount() =>
        Status = $"Đã nhận {Keys.Count(k => k.Tested)} / {Keys.Count} phím. Vàng là đang giữ. Bấm Esc 3 lần liền để dừng. Phím Fn thường không gửi tín hiệu.";
}

public partial class DevicePage : UserControl
{
    private const int KeyDownMessage = 0x100, KeyUpMessage = 0x101, SystemKeyDownMessage = 0x104, SystemKeyUpMessage = 0x105;
    private readonly KeyboardModel _model = new();

    public DevicePage()
    {
        InitializeComponent();
        DataContext = _model;
        IsVisibleChanged += (_, _) => { if (!IsVisible) StopKeyboard(); };
    }

    private void Keyboard_Click(object sender, RoutedEventArgs e)
    {
        if (_model.Running) { StopKeyboard(); return; }
        _model.Start();
        ComponentDispatcher.ThreadFilterMessage += FilterMessage;
    }

    private void StopKeyboard()
    {
        ComponentDispatcher.ThreadFilterMessage -= FilterMessage;
        _model.Stop();
    }

    /// <summary>Sees keys before WPF does, so that Tab, Space and the like are tested and not acted on.</summary>
    private void FilterMessage(ref MSG message, ref bool handled)
    {
        if (message.message is not (KeyDownMessage or KeyUpMessage or SystemKeyDownMessage or SystemKeyUpMessage)) return;
        _model.Press((int)(message.lParam >> 16) & 0x1FF, message.message is KeyDownMessage or SystemKeyDownMessage);
        handled = true;
        if (!_model.Running) StopKeyboard();
    }

    private void Screen_Click(object sender, RoutedEventArgs e)
    {
        StopKeyboard();
        new ScreenTestWindow(Window.GetWindow(this)!).ShowDialog();
    }
}

/// <summary>Covers one monitor with plain colors.</summary>
public sealed class ScreenTestWindow : Window
{
    private static readonly Brush[] Colors =
    [
        Brushes.Black, Brushes.White, Brushes.Red, Brushes.Lime, Brushes.Blue, Brushes.Gray,
        new LinearGradientBrush(System.Windows.Media.Colors.Black, System.Windows.Media.Colors.White, 0)
    ];
    private int _index;

    public ScreenTestWindow(Window owner)
    {
        Owner = owner;
        Title = "Test màn hình";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Cursor = Cursors.None;
        Background = Colors[0];
        // Maximizing fills the monitor the window starts on.
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SourceInitialized += (_, _) => WindowState = WindowState.Maximized;
        MouseLeftButtonDown += (_, _) => Step(1);
        MouseRightButtonDown += (_, _) => Step(-1);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (e.Key is Key.Space or Key.Right or Key.Enter) Step(1);
            else if (e.Key == Key.Left) Step(-1);
        };
    }

    private void Step(int by)
    {
        _index = (_index + by + Colors.Length) % Colors.Length;
        Background = Colors[_index];
    }
}
