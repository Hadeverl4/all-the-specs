using System.Security.Principal;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;

namespace AllTheSpecs.Services;

/// <summary>Owns the hardware library. Not thread-safe: use it from one thread at a time.</summary>
public sealed class SensorService : IDisposable
{
    // Storage stays off: the library can hang while scanning drives, seen with two USB SSDs attached. DiskReader covers the drives.
    private readonly Computer _computer = new()
    {
        IsCpuEnabled = true, IsGpuEnabled = true, IsMemoryEnabled = true, IsMotherboardEnabled = true,
        IsBatteryEnabled = true, IsControllerEnabled = true
    };

    public static bool IsAdmin { get; } =
        new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public static bool HasDriver => PawnIo.IsInstalled;

    public void Open() => _computer.Open();

    public List<SensorReading> Read()
    {
        var sensors = new List<SensorReading>();
        foreach (var hardware in _computer.Hardware) Collect(hardware, sensors);
        return sensors;
    }

    private static void Collect(IHardware hardware, List<SensorReading> output)
    {
        try { hardware.Update(); }
        catch (Exception) { return; } // e.g. a USB drive pulled out mid-read; the next round tries again

        foreach (var s in hardware.Sensors)
        {
            if (s.Value is not float value || !float.IsFinite(value) || !IsReal(hardware, s.SensorType, value)) continue;
            bool advanced = s.IsDefaultHidden || s.SensorType == SensorType.Timing || s.Name.StartsWith("D3D") || s.Name.Contains("Distance to TjMax");
            output.Add(new($"{s.Identifier}", hardware.Name, $"{hardware.HardwareType}", $"{s.SensorType}", s.Name, value, advanced));
        }
        foreach (var sub in hardware.SubHardware) Collect(sub, output);
    }

    /// <summary>Drops placeholders the library returns when it could not read the chip.</summary>
    private static bool IsReal(IHardware hardware, SensorType type, float value) => type switch
    {
        SensorType.Temperature => value is > 0 and < 150,
        SensorType.Power or SensorType.Clock when hardware.HardwareType == HardwareType.Cpu => value > 0,
        _ => true
    };

    public void Dispose() => _computer.Close();
}
