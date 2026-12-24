using System.Diagnostics;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace AllTheSpecs.Services;

/// <param name="Machine">Registered for every user, so changing it needs administrator rights.</param>
/// <param name="ApprovedKey">Where Windows remembers whether the entry is switched off.</param>
public sealed record StartupApp(string Name, string Command, string Publisher, bool FileMissing, bool Machine, string ApprovedKey, string ValueName, bool Enabled)
{
    public string Scope => Machine ? "Mọi người dùng" : "Chỉ bạn";
    public string Note => FileMissing ? "File không còn" : Publisher;
    public bool CanChange => !Machine || SensorService.IsAdmin;
}

/// <summary>Programs that start with Windows, switched on and off the same way Task Manager does it.</summary>
public static class StartupApps
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run",
        Run32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
        Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static List<StartupApp> Read() =>
    [
        .. new[]
        {
            FromRegistry(false, Run, "Run"), FromRegistry(true, Run, "Run"), FromRegistry(true, Run32, "Run32"),
            FromFolder(false, Environment.SpecialFolder.Startup), FromFolder(true, Environment.SpecialFolder.CommonStartup)
        }.SelectMany(a => a).OrderByDescending(a => a.Enabled).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
    ];

    /// <summary>Reversible: the entry itself stays, only its on/off mark changes.</summary>
    public static void SetEnabled(StartupApp app, bool enabled)
    {
        using var key = Hive(app.Machine).CreateSubKey(app.ApprovedKey, writable: true);
        var mark = new byte[12];
        mark[0] = (byte)(enabled ? 2 : 3);
        if (!enabled) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(mark, 4);
        key.SetValue(app.ValueName, mark, RegistryValueKind.Binary);
    }

    private static RegistryKey Hive(bool machine) => machine ? Registry.LocalMachine : Registry.CurrentUser;

    private static IEnumerable<StartupApp> FromRegistry(bool machine, string path, string approved)
    {
        using var key = Hive(machine).OpenSubKey(path);
        foreach (string name in key?.GetValueNames() ?? [])
            if (name.Length > 0 && key!.GetValue(name) is string command && command.Length > 0)
                yield return Create(name, command, Executable(command), machine, Approved + approved, name);
    }

    private static IEnumerable<StartupApp> FromFolder(bool machine, Environment.SpecialFolder folder)
    {
        string path = Environment.GetFolderPath(folder);
        if (!Directory.Exists(path)) yield break;
        foreach (string file in Directory.EnumerateFiles(path))
            if (!Path.GetFileName(file).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                yield return Create(Path.GetFileNameWithoutExtension(file), file, file, machine, Approved + "StartupFolder", Path.GetFileName(file));
    }

    private static StartupApp Create(string name, string command, string file, bool machine, string approvedKey, string valueName)
    {
        // A bare name such as "rundll32.exe" is found through PATH, so it cannot be called missing.
        bool missing = Path.IsPathFullyQualified(file) && !File.Exists(file);
        string publisher = "";
        if (!missing && File.Exists(file))
            try { publisher = FileVersionInfo.GetVersionInfo(file).CompanyName?.Trim() ?? ""; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return new(name, command, publisher, missing, machine, approvedKey, valueName, IsEnabled(machine, approvedKey, valueName));
    }

    private static bool IsEnabled(bool machine, string approvedKey, string valueName)
    {
        try
        {
            using var key = Hive(machine).OpenSubKey(approvedKey);
            // Odd first byte: switched off. No mark: never touched, so on.
            return key?.GetValue(valueName) is not byte[] { Length: > 0 } mark || (mark[0] & 1) == 0;
        }
        catch (SecurityException) { return true; }
    }

    /// <summary>The program part of a command line.</summary>
    public static string Executable(string command)
    {
        command = Environment.ExpandEnvironmentVariables(command.Trim());
        if (command.StartsWith('"')) return command[1..].Split('"')[0];
        int end = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return end >= 0 ? command[..(end + 4)] : command.Split(' ')[0];
    }
}
