using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AllTheSpecs;

/// <summary>Icon in the notification area; shows the CPU temperature when it is known.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly Icon _appIcon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!)!;
    private (int? Number, bool Hot) _shown = (null, false);

    public TrayIcon(Action open, Action exit)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Mở All The Specs", null, (_, _) => open());
        menu.Items.Add("Thoát", null, (_, _) => exit());
        _icon = new NotifyIcon { Icon = _appIcon, Text = "All The Specs", ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) open(); };
        _icon.BalloonTipClicked += (_, _) => open();
    }

    public void Update(Metrics m, int cpuLimit)
    {
        string Part(string name, float? temp, float? load) =>
            $"{name}{(temp is float t ? $" {t:0} °C" : "")}{(load is float l ? $" {l:0} %" : "")}";
        _icon.Text = string.Join("\n", [Part("CPU", m.CpuTemp, m.CpuLoad), .. m.HasGpu ? [Part("GPU", m.GpuTemp, m.GpuLoad)] : (string[])[], Part("RAM", null, m.RamLoad)]);

        (int?, bool) next = m.CpuTemp is float cpu ? ((int)Math.Round(cpu), cpu >= cpuLimit) : (null, false);
        if (next == _shown) return;
        _shown = next;
        var old = _icon.Icon;
        _icon.Icon = _shown.Number is int number ? Draw(number, _shown.Hot) : _appIcon;
        if (old != _appIcon) old?.Dispose();
    }

    public void Notify(string title, string text, bool warning) =>
        _icon.ShowBalloonTip(5000, title, text, warning ? ToolTipIcon.Warning : ToolTipIcon.Info);

    private static Icon Draw(int number, bool hot)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        using (var back = new SolidBrush(hot ? Color.FromArgb(0xDC, 0x3C, 0x3D) : Color.FromArgb(0x25, 0x25, 0x25)))
        using (var font = new Font("Segoe UI", number > 99 ? 15 : 21, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.FillRectangle(back, 0, 0, 32, 32);
            g.DrawString($"{number}", font, Brushes.White, new RectangleF(0, 0, 32, 32), format);
        }
        nint handle = bitmap.GetHicon();
        try { using var borrowed = Icon.FromHandle(handle); return (Icon)borrowed.Clone(); }
        finally { DestroyIcon(handle); }
    }

    public void Dispose()
    {
        _icon.Visible = false; // otherwise a dead icon stays until the mouse passes over it
        _icon.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint handle);
}
