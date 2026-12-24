using System.IO;
using System.Text.Json;

namespace AllTheSpecs;

/// <summary>User choices, kept in %APPDATA%\AllTheSpecs\settings.json.</summary>
public sealed class Settings
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AllTheSpecs", "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public bool AlertsEnabled { get; set; } = true;
    public int CpuLimit { get; set; } = 95;
    public int GpuLimit { get; set; } = 87;
    public int DiskLimit { get; set; } = 70;
    public bool MinimizeToTray { get; set; } = true;

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the choice still holds until exit
    }
}
