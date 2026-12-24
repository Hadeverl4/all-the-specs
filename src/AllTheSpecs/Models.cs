using System.ComponentModel;

namespace AllTheSpecs;

public record InfoRow(string Label, string Value);

public record InfoSection(string Title, List<InfoRow> Rows);

public record SensorReading(string Id, string Hardware, string HardwareType, string Type, string Name, float Value, bool IsAdvanced);

public record SmartRow(string Id, string Name, string Current, string Worst, string Threshold, string Raw);

public record DiskInfo(
    int Number, string Model, string Bus, string Size, string Letters, string Firmware, string Serial,
    string Status, int? Temperature, int? Life, string PowerOnHours, string PowerCycles,
    string HostReads, string HostWrites, List<SmartRow> Attributes, bool HasSmart)
{
    public ulong HotMinutes { get; init; }
    public ulong UnsafeShutdowns { get; init; }
    public string Title => $"{Model}{(Letters.Length > 0 ? $"  ({Letters})" : "")}";
    public string TemperatureText => Temperature is int t ? $"{t} °C" : "—";
    public string LifeText => Life is int l ? $"{l} %" : "—";
}

/// <summary>One line in the sensor table; keeps min/max since the app started or was reset.</summary>
public sealed class SensorRow(SensorReading first) : INotifyPropertyChanged
{
    private float _value = first.Value, _min = first.Value, _max = first.Value;

    public string Hardware { get; } = first.Hardware;
    public string Type { get; } = first.Type;
    public string TypeText { get; } = Format.SensorType(first.Type);
    public string Name { get; } = first.Name;
    public bool IsAdvanced { get; } = first.IsAdvanced;
    public string Value => Format.Sensor(Type, _value);
    public string Min => Format.Sensor(Type, _min);
    public string Max => Format.Sensor(Type, _max);

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Update(float value)
    {
        _value = value;
        _min = Math.Min(_min, value);
        _max = Math.Max(_max, value);
        PropertyChanged?.Invoke(this, new(null));
    }

    public void ResetRange()
    {
        _min = _max = _value;
        PropertyChanged?.Invoke(this, new(null));
    }
}
