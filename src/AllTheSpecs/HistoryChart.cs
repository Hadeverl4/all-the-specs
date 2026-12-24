using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace AllTheSpecs;

public sealed record ChartSeries(string Name, Func<Metrics, float?> Value);

public sealed record ChartLimit(string Name, double Value);

/// <param name="Max">Null picks a round maximum from the visible data.</param>
public sealed record ChartModel(string Title, string SensorType, double Min, double? Max, double Step, List<ChartSeries> Series)
{
    public List<ChartLimit> Limits { get; set; } = [];
}

/// <summary>Line chart of the recent past. The legend carries the current values, hovering shows older ones.</summary>
public sealed class HistoryChart : FrameworkElement
{
    // Fixed order, checked for color-blind readers against each background.
    private static readonly Brush[] Light = Palette("#257de0", "#f47230", "#00b894"), Dark = Palette("#338ced", "#e76624", "#00a888");
    private static readonly Typeface Normal = new("Segoe UI"),
        Bold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly TimeSpan Gap = TimeSpan.FromSeconds(10);

    public static readonly DependencyProperty ModelProperty = Register(nameof(Model), typeof(ChartModel), null);
    public static readonly DependencyProperty HistoryProperty = Register(nameof(History), typeof(History), null);
    public static readonly DependencyProperty MinutesProperty = Register(nameof(Minutes), typeof(int), 5);
    /// <summary>Changes with every new sample, so that the chart redraws.</summary>
    public static readonly DependencyProperty RevisionProperty = Register(nameof(Revision), typeof(int), 0);

    private Point? _pointer;

    public ChartModel? Model { get => (ChartModel?)GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public History? History { get => (History?)GetValue(HistoryProperty); set => SetValue(HistoryProperty, value); }
    public int Minutes { get => (int)GetValue(MinutesProperty); set => SetValue(MinutesProperty, value); }
    public int Revision { get => (int)GetValue(RevisionProperty); set => SetValue(RevisionProperty, value); }

    private static DependencyProperty Register(string name, Type type, object? value) =>
        DependencyProperty.Register(name, type, typeof(HistoryChart), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    private static Brush[] Palette(params string[] colors) => [.. colors.Select(Solid)];

    private static Brush Solid(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    protected override void OnMouseMove(MouseEventArgs e) { _pointer = e.GetPosition(this); InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { _pointer = null; InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        // A transparent fill makes the whole area react to the mouse.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Model is not { } model || History is not { } history || ActualWidth < 160 || ActualHeight < 110) return;

        var ink = TryFindResource("TextFillColorPrimaryBrush") as SolidColorBrush ?? Brushes.Black;
        bool dark = ink.Color.R > 127;
        var (colors, muted, grid, surface) = dark
            ? (Dark, Solid("#9c9c9c"), Solid("#3a3a3a"), Solid("#2b2b2b"))
            : (Light, Solid("#666666"), Solid("#e7e7e7"), Solid("#ffffff"));

        var plot = new Rect(new Point(44, 38), new Point(ActualWidth - 12, ActualHeight - 24));
        var end = history.Samples.Count > 0 ? history.Samples[^1].Time : DateTime.Now;
        var start = end - TimeSpan.FromMinutes(Minutes);
        var samples = history.Samples.Where(s => s.Time >= start).ToList();
        var values = model.Series.SelectMany(s => samples.Select(s.Value)).OfType<float>().ToList();
        double max = model.Max ?? RoundUp(values.Count > 0 ? values.Max() : 0);
        double step = model.Max is null ? max / 2 : model.Step;

        double X(DateTime t) => plot.Left + (t - start) / (end - start) * plot.Width;
        double Y(double v) => plot.Bottom - (Math.Clamp(v, model.Min, max) - model.Min) / (max - model.Min) * plot.Height;

        DrawLegend(dc, model, samples, colors, ink, muted);

        var gridPen = new Pen(grid, 1);
        for (double v = model.Min; v <= max + 0.001; v += step)
        {
            double y = Math.Round(Y(v)) + 0.5;
            dc.DrawLine(gridPen, new(plot.Left, y), new(plot.Right, y));
            var label = Text($"{v:0.#}", 11, muted);
            dc.DrawText(label, new(plot.Left - 8 - label.Width, y - label.Height / 2));
        }
        foreach (var (at, label) in new[] { (0.0, $"{Minutes} phút trước"), (0.5, $"{Minutes / 2.0:0.#} phút"), (1.0, "Bây giờ") })
        {
            var text = Text(label, 11, muted);
            dc.DrawText(text, new(plot.Left + at * (plot.Width - text.Width), plot.Bottom + 6));
        }

        if (values.Count == 0)
        {
            var empty = Text("Chưa đọc được số liệu này", 13, muted);
            dc.DrawText(empty, new(plot.Left + (plot.Width - empty.Width) / 2, plot.Top + (plot.Height - empty.Height) / 2));
            return;
        }

        var limitPen = new Pen(muted, 1.5) { DashStyle = new DashStyle([4, 2.7], 0) };
        var limits = model.Limits.Where(l => l.Value > model.Min && l.Value <= max).OrderByDescending(l => l.Value).ToList();
        foreach (var limit in limits)
        {
            double y = Y(limit.Value);
            dc.DrawLine(limitPen, new(plot.Left, y), new(plot.Right, y));
            // The highest name goes above its line and the other below, so that close limits do not overlap.
            var name = Text(limit.Name, 10, muted);
            dc.DrawText(name, new(plot.Left + 6, limit == limits[0] ? y - name.Height - 1 : y + 1));
        }

        for (int i = 0; i < model.Series.Count; i++)
            dc.DrawGeometry(null, LinePen(colors[i]), Line(samples, model.Series[i].Value, X, Y));

        if (_pointer is { } p && plot.Contains(p))
            DrawReadout(dc, model, samples.MinBy(s => Math.Abs(X(s.Time) - p.X))!, plot, X, Y, colors, ink, muted, surface);
    }

    private static Pen LinePen(Brush brush) =>
        new(brush, 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

    private static StreamGeometry Line(List<Metrics> samples, Func<Metrics, float?> value, Func<DateTime, double> x, Func<double, double> y)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        DateTime? previous = null;
        foreach (var s in samples)
        {
            if (value(s) is not float v) { previous = null; continue; }
            var point = new Point(x(s.Time), y(v));
            // Break the line where data is missing, for example while the computer slept.
            if (previous is null || s.Time - previous > Gap) context.BeginFigure(point, false, false);
            else context.LineTo(point, true, true);
            previous = s.Time;
        }
        return geometry;
    }

    private void DrawLegend(DrawingContext dc, ChartModel model, List<Metrics> samples, Brush[] colors, Brush ink, Brush muted)
    {
        var title = Text(model.Title, 14, ink, Bold);
        dc.DrawText(title, new(0, 4));
        double x = ActualWidth - 12;
        for (int i = model.Series.Count - 1; i >= 0; i--)
        {
            var now = samples.Count > 0 ? model.Series[i].Value(samples[^1]) : null;
            var value = Text(now is float v ? Format.Sensor(model.SensorType, v) : "—", 12, ink, Bold);
            var name = Text(model.Series[i].Name, 12, muted);
            x -= value.Width;
            dc.DrawText(value, new(x, 6));
            x -= name.Width + 6;
            dc.DrawText(name, new(x, 6));
            x -= 20;
            dc.DrawLine(LinePen(colors[i]), new(x, 14), new(x + 13, 14));
            x -= 18;
        }
    }

    private void DrawReadout(DrawingContext dc, ChartModel model, Metrics sample, Rect plot, Func<DateTime, double> toX,
        Func<double, double> toY, Brush[] colors, Brush ink, Brush muted, Brush surface)
    {
        double x = toX(sample.Time);
        dc.DrawLine(new Pen(muted, 1), new(x, plot.Top), new(x, plot.Bottom));
        var rows = model.Series.Select((s, i) => (s.Name, Value: s.Value(sample), Color: colors[i])).Where(r => r.Value is not null).ToList();
        foreach (var row in rows) dc.DrawEllipse(row.Color, new Pen(surface, 2), new(x, toY(row.Value!.Value)), 5, 5);

        var time = Text(sample.Time.ToString("HH:mm:ss"), 11, muted);
        var texts = rows.Select(r => (Value: Text(Format.Sensor(model.SensorType, r.Value!.Value), 12, ink, Bold), Name: Text(r.Name, 12, muted), r.Color)).ToList();
        double width = Math.Max(time.Width, texts.Select(t => t.Value.Width + t.Name.Width + 28).DefaultIfEmpty(0).Max()) + 20;
        double height = 28 + texts.Count * 18;
        double left = x + 12 + width > plot.Right ? x - 12 - width : x + 12;
        dc.DrawRoundedRectangle(surface, new Pen(muted, 0.5), new(left, plot.Top + 4, width, height), 6, 6);
        dc.DrawText(time, new(left + 10, plot.Top + 9));
        double y = plot.Top + 26;
        foreach (var (value, name, color) in texts)
        {
            dc.DrawLine(LinePen(color), new(left + 11, y + 8), new(left + 21, y + 8));
            dc.DrawText(value, new(left + 28, y));
            dc.DrawText(name, new(left + 34 + value.Width, y));
            y += 18;
        }
    }

    private static double RoundUp(double value) =>
        new double[] { 10, 20, 40, 60, 100, 200, 300, 400, 600, 1000 }.FirstOrDefault(n => n >= value, value);

    private FormattedText Text(string text, double size, Brush brush, Typeface? face = null) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face ?? Normal, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
}
