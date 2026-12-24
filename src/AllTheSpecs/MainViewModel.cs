using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using AllTheSpecs.Services;

namespace AllTheSpecs;

public record Tile(string Title, string Value, string Detail, double Percent);

public sealed class MainViewModel : Observable
{
    private readonly Dictionary<string, SensorRow> _rows = [];
    private readonly string _cycles;
    private List<DiskInfo> _disks = [];
    private readonly AlertMonitor _alerts = new();
    private float? _peakCpu, _peakGpu;
    private string _search = "", _status = "Đang đọc phần cứng…";
    private bool _showAdvanced;
    private DiskInfo? _selectedDisk;

    public MainViewModel()
    {
        UpdateLimits();
        SensorView = CollectionViewSource.GetDefaultView(Sensors);
        SensorView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(SensorRow.Hardware)));
        SensorView.Filter = o => o is SensorRow r && (ShowAdvanced || !r.IsAdvanced) &&
            (Search.Length == 0 || $"{r.Hardware} {r.TypeText} {r.Name}".Contains(Search, StringComparison.CurrentCultureIgnoreCase));
        ulong cycles = Wmi.Query("SELECT * FROM BatteryCycleCount", @"root\wmi").FirstOrDefault()?.Number("CycleCount") ?? 0;
        _cycles = cycles > 0 ? $"{cycles}" : "Máy không báo";
    }

    private static readonly TimeSpan HoldTime = TimeSpan.FromSeconds(10);

    public event Action<string, string>? Alert;

    public Settings Settings { get; } = Settings.Load();
    public Metrics Now { get; private set; } = new(DateTime.Now);
    public History History { get; } = new();
    public int Revision { get; private set => Set(ref field, value); }
    public int ChartMinutes { get; set => Set(ref field, value); } = 5;
    public int[] ChartRanges { get; } = [5, 15, 60];
    public List<ChartModel> Charts { get; } =
    [
        new("Nhiệt độ (°C)", "Temperature", 30, 110, 20, [new("CPU", m => m.CpuTemp), new("GPU", m => m.GpuTemp)]),
        new("Tải (%)", "Load", 0, 100, 25, [new("CPU", m => m.CpuLoad), new("GPU", m => m.GpuLoad), new("RAM", m => m.RamLoad)]),
        new("Công suất (W)", "Power", 0, null, 0, [new("CPU", m => m.CpuPower), new("GPU", m => m.GpuPower)])
    ];

    public ObservableCollection<InfoRow> AlertLog { get; } = [];
    public bool AlertsEnabled { get => Settings.AlertsEnabled; set { Settings.AlertsEnabled = value; SettingsChanged(); } }
    public int CpuLimit { get => Settings.CpuLimit; set { Settings.CpuLimit = value; SettingsChanged(); } }
    public int GpuLimit { get => Settings.GpuLimit; set { Settings.GpuLimit = value; SettingsChanged(); } }
    public int DiskLimit { get => Settings.DiskLimit; set { Settings.DiskLimit = value; SettingsChanged(); } }
    public bool MinimizeToTray { get => Settings.MinimizeToTray; set { Settings.MinimizeToTray = value; SettingsChanged(); } }

    private void SettingsChanged([CallerMemberName] string? name = null)
    {
        UpdateLimits();
        Raise(name);
    }

    public List<Finding> Findings { get; private set => Set(ref field, value); } = [];
    public string Verdict { get; private set => Set(ref field, value); } = Health.Verdict([]);
    public string ReportStatus { get; set => Set(ref field, value); } = "";
    public HealthInput HealthInput => new(Hardware, Disks, Now, _peakCpu, _peakGpu);

    public ObservableCollection<SensorRow> Sensors { get; } = [];
    public ICollectionView SensorView { get; }
    public List<Tile> Tiles { get; private set => Set(ref field, value); } = [];
    public List<InfoSection> Hardware { get; private set => Set(ref field, value); } = [];
    public List<InfoRow> Summary { get; private set => Set(ref field, value); } = [];
    public List<InfoRow> Battery { get; private set => Set(ref field, value); } = [];
    public List<DiskInfo> Disks { get => _disks; private set => Set(ref _disks, value); }
    public DiskInfo? SelectedDisk { get => _selectedDisk; set => Set(ref _selectedDisk, value); }
    public string Status { get => _status; set => Set(ref _status, value); }
    public string Search { get => _search; set { Set(ref _search, value); SensorView.Refresh(); } }
    public bool ShowAdvanced { get => _showAdvanced; set { Set(ref _showAdvanced, value); SensorView.Refresh(); } }

    /// <summary>Empty when every sensor can be read.</summary>
    public string Warning { get; } =
        !SensorService.IsAdmin ? "Đang chạy không có quyền admin: thiếu nhiệt độ CPU, xung nhịp và SMART của ổ SATA/USB."
        : !SensorService.HasDriver ? "Chưa cài driver PawnIO (pawnio.eu): thiếu nhiệt độ CPU và tốc độ quạt."
        : "";
    public bool HasWarning => Warning.Length > 0;
    public bool CanElevate => !SensorService.IsAdmin;

    public void SetHardware(List<InfoSection> sections)
    {
        Hardware = sections;
        string Find(string section, string label) => sections
            .Where(s => s.Title == section).SelectMany(s => s.Rows).FirstOrDefault(r => r.Label == label)?.Value ?? "—";
        Summary =
        [
            new("Máy", Find("Hệ thống", "Máy")),
            new("Windows", Find("Hệ thống", "Windows")),
            new("CPU", Find("CPU", "Tên")),
            .. sections.Where(s => s.Title.StartsWith("GPU ·")).Select(s => new InfoRow("GPU", s.Title[6..])),
            new("RAM", $"{Find("RAM", "Tổng dung lượng")}, {Find("RAM", "Số thanh")}"),
            new("Mainboard", $"{Find("Mainboard", "Model")}, BIOS {Find("Mainboard", "Phiên bản BIOS")}")
        ];
    }

    public void ApplySensors(List<SensorReading> sensors)
    {
        AddRows(sensors);
        Now = Metrics.From(sensors, DateTime.Now);
        History.Add(Now);
        Revision++;
        _peakCpu = Max(_peakCpu, Now.CpuTemp);
        _peakGpu = Max(_peakGpu, Now.GpuTemp);
        Tiles = BuildTiles();
        CheckHeat("CPU", Now.CpuTemp, Settings.CpuLimit, HoldTime);
        CheckHeat("GPU", Now.GpuTemp, Settings.GpuLimit, HoldTime);
        if (Findings.Count == 0) RefreshHealth();
        UpdateBattery(sensors);
        Status = $"Cập nhật lúc {DateTime.Now:HH:mm:ss}";
    }

    public void ApplyDisks(List<DiskInfo> disks)
    {
        int selected = SelectedDisk?.Number ?? -1;
        Disks = disks;
        SelectedDisk = disks.FirstOrDefault(d => d.Number == selected) ?? disks.FirstOrDefault();
        AddRows(disks.Where(d => d.Temperature is not null).Select(d =>
            new SensorReading($"/disk/{d.Number}/{d.Serial}", d.Title, "Storage", "Temperature", "Nhiệt độ ổ", d.Temperature!.Value, false)));
        Tiles = BuildTiles();
        // Drives heat up slowly and are read every 30 seconds, so one reading is enough.
        foreach (var d in disks) CheckHeat($"Ổ {d.Title}", d.Temperature, Settings.DiskLimit, TimeSpan.Zero);
        RefreshHealth();
    }

    private static float? Max(float? a, float? b) => a is null ? b : b is null ? a : Math.Max(a.Value, b.Value);

    private void CheckHeat(string part, float? temperature, int limit, TimeSpan hold)
    {
        if (!Settings.AlertsEnabled || !_alerts.Check(part, temperature, limit, hold, DateTime.Now)) return;
        string text = $"{part} đang {temperature:0} °C (ngưỡng {limit} °C)";
        AlertLog.Insert(0, new($"{DateTime.Now:HH:mm:ss}", text));
        Alert?.Invoke("Nhiệt độ cao", text);
    }

    public void RefreshHealth()
    {
        // Wait until the first sensor round, or every part would look unreadable.
        if (History.Samples.Count == 0) return;
        Findings = [.. Health.Check(HealthInput).OrderByDescending(f => f.Level)];
        Verdict = Health.Verdict(Findings);
    }

    private void UpdateLimits()
    {
        Charts[0].Limits = Settings.AlertsEnabled
            ? [new($"Ngưỡng CPU {Settings.CpuLimit} °C", Settings.CpuLimit), new($"Ngưỡng GPU {Settings.GpuLimit} °C", Settings.GpuLimit)] : [];
        Revision++;
    }

    private void AddRows(IEnumerable<SensorReading> readings)
    {
        foreach (var s in readings)
        {
            if (_rows.TryGetValue(s.Id, out var row)) row.Update(s.Value);
            else Sensors.Add(_rows[s.Id] = new SensorRow(s));
        }
    }

    public void ResetRanges()
    {
        foreach (var row in Sensors) row.ResetRange();
    }

    private List<Tile> BuildTiles()
    {
        var m = Now;
        List<Tile> tiles = [new("CPU", Text("Load", m.CpuLoad), Join(Text("Temperature", m.CpuTemp), Text("Power", m.CpuPower)), m.CpuLoad ?? 0)];
        if (m.HasGpu)
            tiles.Add(new("GPU", Text("Load", m.GpuLoad), Join(Text("Temperature", m.GpuTemp), Text("Power", m.GpuPower)), m.GpuLoad ?? 0));
        tiles.Add(new("RAM", Text("Load", m.RamLoad),
            m.RamUsed + m.RamFree is float total ? $"{m.RamUsed:0.0} / {total:0.0} GB" : "—", m.RamLoad ?? 0));
        foreach (var d in Disks)
            tiles.Add(new($"Ổ {(d.Letters.Length > 0 ? d.Letters : d.Number)}", d.Life is null ? d.Size : d.LifeText,
                Join(d.Status, d.TemperatureText), d.Life ?? 0));
        if (m.BatteryCharge is float charge)
            tiles.Add(new("Pin", $"{charge:0} %", m.BatteryWear is float worn ? $"Đã chai {worn:0.#} %" : "—", charge));
        return tiles;
    }

    private void UpdateBattery(List<SensorReading> all)
    {
        var b = all.Where(s => s.HardwareType == "Battery").ToList();
        if (b.Count == 0) { Battery = [new("Pin", "Máy này không có pin")]; return; }
        float? degradation = Metrics.Get(b, "Level", "Degradation Level");
        // The library names the sensors after the direction the power flows in.
        var rate = b.FirstOrDefault(s => s.Type == "Power");
        Battery =
        [
            new("Đang còn", Text("Level", Metrics.Get(b, "Level", "Charge Level"))),
            new("Độ chai", Text("Level", degradation)),
            new("Dung lượng thiết kế", Text("Energy", Metrics.Get(b, "Energy", "Designed Capacity"))),
            new("Dung lượng khi sạc đầy", Text("Energy", Metrics.Get(b, "Energy", "Fully-Charged Capacity"))),
            new("Năng lượng hiện có", Text("Energy", Metrics.Get(b, "Energy", "Remaining Capacity"))),
            new("Điện áp", Text("Voltage", Metrics.Get(b, "Voltage", "Voltage"))),
            new(rate?.Name switch { "Charge Rate" => "Công suất sạc", "Discharge Rate" => "Công suất xả", _ => "Công suất sạc/xả" },
                Text("Power", rate?.Value)),
            new("Số lần sạc", _cycles)
        ];
    }

    private static string Text(string type, float? value) => value is float v ? Format.Sensor(type, v) : "—";

    private static string Join(params string[] parts) =>
        string.Join(" · ", parts.Where(p => p != "—")) is { Length: > 0 } text ? text : "—";
}
