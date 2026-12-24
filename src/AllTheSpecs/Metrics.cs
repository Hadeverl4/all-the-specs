namespace AllTheSpecs;

/// <summary>The headline numbers of one moment. Null means the sensor could not be read.</summary>
public sealed record Metrics(DateTime Time)
{
    public float? CpuTemp { get; init; }
    public float? CpuLoad { get; init; }
    public float? CpuPower { get; init; }
    public float? GpuTemp { get; init; }
    public float? GpuLoad { get; init; }
    public float? GpuPower { get; init; }
    public float? RamLoad { get; init; }
    public float? RamUsed { get; init; }
    public float? RamFree { get; init; }
    public float? BatteryCharge { get; init; }
    public float? BatteryWear { get; init; }
    public bool HasGpu { get; init; }

    public static Metrics From(List<SensorReading> all, DateTime time)
    {
        var cpu = all.Where(s => s.HardwareType == "Cpu").ToList();
        // The discrete card matters more than the graphics built into the CPU.
        var gpu = all.Where(s => s.HardwareType is "GpuNvidia" or "GpuAmd").ToList();
        if (gpu.Count == 0) gpu = [.. all.Where(s => s.HardwareType == "GpuIntel")];
        var ram = all.Where(s => s.Id.StartsWith("/ram/")).ToList();
        var battery = all.Where(s => s.HardwareType == "Battery").ToList();
        return new Metrics(time)
        {
            CpuTemp = Get(cpu, "Temperature", "CPU Package", "Core (Tctl/Tdie)", "Core Max"),
            CpuLoad = Get(cpu, "Load", "CPU Total"),
            CpuPower = Get(cpu, "Power", "CPU Package", "Package"),
            GpuTemp = Get(gpu, "Temperature", "GPU Core"),
            GpuLoad = Get(gpu, "Load", "GPU Core", "D3D 3D"),
            GpuPower = Get(gpu, "Power", "GPU Package", "GPU Power"),
            RamLoad = Get(ram, "Load", "Memory"),
            RamUsed = Get(ram, "Data", "Memory Used"),
            RamFree = Get(ram, "Data", "Memory Available"),
            BatteryCharge = Get(battery, "Level", "Charge Level"),
            BatteryWear = Get(battery, "Level", "Degradation Level"),
            HasGpu = gpu.Count > 0
        };
    }

    public static float? Get(IEnumerable<SensorReading> list, string type, params string[] names) =>
        names.Select(n => list.FirstOrDefault(s => s.Type == type && s.Name == n)).FirstOrDefault(s => s is not null)?.Value;
}

/// <summary>The last hour of metrics, oldest first.</summary>
public sealed class History
{
    public static readonly TimeSpan Length = TimeSpan.FromHours(1);

    private readonly List<Metrics> _samples = [];
    public IReadOnlyList<Metrics> Samples => _samples;

    public void Add(Metrics sample)
    {
        _samples.Add(sample);
        int old = _samples.FindIndex(s => sample.Time - s.Time <= Length);
        // Trim in batches; removing from the front shifts the whole list.
        if (old >= 60) _samples.RemoveRange(0, old);
    }
}
