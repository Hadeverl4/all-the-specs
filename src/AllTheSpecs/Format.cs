namespace AllTheSpecs;

public static class Format
{
    public static string Sensor(string type, float v) => type switch
    {
        "Temperature" => $"{v:0.#} °C",
        "Load" or "Level" or "Control" or "Humidity" => $"{v:0.#} %",
        "Clock" => $"{v:0} MHz",
        "Voltage" => $"{v:0.000} V",
        "Current" => $"{v:0.00} A",
        "Power" => $"{v:0.0} W",
        "Fan" => $"{v:0} RPM",
        "Data" => $"{v:0.0} GB",
        "SmallData" => $"{v:0} MB",
        "Energy" => $"{v / 1000:0.0} Wh",
        "Throughput" => v >= 1 << 20 ? $"{v / (1 << 20):0.0} MB/s" : $"{v / 1024:0} KB/s",
        "Timing" => $"{v:0.###} ns",
        "TimeSpan" => $"{TimeSpan.FromSeconds(v):g}",
        _ => $"{v:0.##}"
    };

    public static string SensorType(string type) => type switch
    {
        "Temperature" => "Nhiệt độ",
        "Load" => "Tải",
        "Level" => "Mức",
        "Clock" => "Xung nhịp",
        "Voltage" => "Điện áp",
        "Current" => "Dòng điện",
        "Power" => "Công suất",
        "Fan" => "Quạt",
        "Control" => "Điều khiển quạt",
        "Data" or "SmallData" => "Dữ liệu",
        "Energy" => "Năng lượng",
        "Throughput" => "Băng thông",
        "Timing" => "Timing",
        "TimeSpan" => "Thời gian",
        _ => type
    };

    /// <summary>Drive makers count in powers of 1000, so disk sizes do too.</summary>
    public static string DiskSize(ulong bytes) =>
        bytes >= 1_000_000_000_000 ? $"{bytes / 1e12:0.##} TB" : $"{bytes / 1e9:0} GB";

    public static string Memory(ulong bytes) =>
        bytes >= 1UL << 30 ? $"{bytes / (double)(1UL << 30):0.##} GB" : $"{bytes / (double)(1UL << 20):0} MB";

    public static string Cache(long bytes) =>
        bytes >= 1 << 20 ? $"{bytes / (double)(1 << 20):0.##} MB" : $"{bytes / 1024} KB";
}
