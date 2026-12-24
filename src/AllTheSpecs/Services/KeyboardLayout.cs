namespace AllTheSpecs.Services;

/// <summary>One key of the on-screen keyboard. Sizes are in key widths.</summary>
public sealed class KeyCap(string label, int scanCode, double x, double y, double width, double height) : Observable
{
    public const double Unit = 40;

    public string Label { get; } = label;
    /// <summary>Position on the keyboard, whatever the layout; keys sent with the extended flag have 0x100 added.</summary>
    public int ScanCode { get; } = scanCode;
    public double Left { get; } = x * Unit;
    public double Top { get; } = y * Unit;
    public double Width { get; } = width * Unit - 4;
    public double Height { get; } = height * Unit - 4;
    public bool Down { get; set => Set(ref field, value); }
    public bool Tested { get; set => Set(ref field, value); }
}

public static class KeyboardLayout
{
    public const double Width = 22.5 * KeyCap.Unit, Height = 6.25 * KeyCap.Unit;

    public static List<KeyCap> Create()
    {
        var keys = new List<KeyCap>();
        // Each entry: label, scan code, width; a null label is a gap.
        void Row(double y, double x, params (string? Label, int Code, double Width)[] row)
        {
            foreach (var (label, code, width) in row)
            {
                if (label is not null) keys.Add(new(label, code, x, y, width, 1));
                x += width;
            }
        }
        (string?, int, double)[] Run(string labels, int first) => [.. labels.Split(' ').Select((l, i) => ((string?)l, first + i, 1.0))];
        (string?, int, double) gap = (null, 0, 0.5);

        Row(0, 0, [("Esc", 0x01, 1), (null, 0, 1), .. Run("F1 F2 F3 F4", 0x3B), gap, .. Run("F5 F6 F7 F8", 0x3F), gap,
            .. Run("F9 F10", 0x43), ("F11", 0x57, 1), ("F12", 0x58, 1), (null, 0, 0.25), ("PrtSc", 0x137, 1), ("ScrLk", 0x46, 1), ("Pause", 0x45, 1)]);
        Row(1.25, 0, [("`", 0x29, 1), .. Run("1 2 3 4 5 6 7 8 9 0 - =", 0x02), ("Backspace", 0x0E, 2), (null, 0, 0.25),
            ("Ins", 0x152, 1), ("Home", 0x147, 1), ("PgUp", 0x149, 1), (null, 0, 0.25), ("Num", 0x145, 1), ("/", 0x135, 1), ("*", 0x37, 1), ("−", 0x4A, 1)]);
        Row(2.25, 0, [("Tab", 0x0F, 1.5), .. Run("Q W E R T Y U I O P [ ]", 0x10), ("\\", 0x2B, 1.5), (null, 0, 0.25),
            ("Del", 0x153, 1), ("End", 0x14F, 1), ("PgDn", 0x151, 1), (null, 0, 0.25), .. Run("7 8 9", 0x47)]);
        Row(3.25, 0, [("Caps", 0x3A, 1.75), .. Run("A S D F G H J K L ; '", 0x1E), ("Enter", 0x1C, 2.25), (null, 0, 3.5), .. Run("4 5 6", 0x4B)]);
        Row(4.25, 0, [("Shift", 0x2A, 2.25), .. Run("Z X C V B N M , . /", 0x2C), ("Shift", 0x36, 2.75), (null, 0, 1.25),
            ("↑", 0x148, 1), (null, 0, 1.25), .. Run("1 2 3", 0x4F)]);
        Row(5.25, 0, ("Ctrl", 0x1D, 1.25), ("Win", 0x15B, 1.25), ("Alt", 0x38, 1.25), ("Space", 0x39, 6.25), ("Alt", 0x138, 1.25),
            ("Win", 0x15C, 1.25), ("Menu", 0x15D, 1.25), ("Ctrl", 0x11D, 1.25), (null, 0, 0.25),
            ("←", 0x14B, 1), ("↓", 0x150, 1), ("→", 0x14D, 1), (null, 0, 0.25), ("0", 0x52, 2), (".", 0x53, 1));
        double pad = 21.5;
        keys.Add(new("+", 0x4E, pad, 2.25, 1, 2));
        keys.Add(new("Enter", 0x11C, pad, 4.25, 1, 2));
        return keys;
    }
}
