using System.Management;
using System.Runtime.InteropServices;

namespace AllTheSpecs.Services;

public static class Wmi
{
    /// <summary>Returns no rows when the class is missing or the query is refused.</summary>
    public static List<ManagementBaseObject> Query(string wql, string scope = @"root\cimv2")
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(scope, wql);
            return [.. searcher.Get().Cast<ManagementBaseObject>()];
        }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or COMException)
        {
            return [];
        }
    }

    public static string Text(this ManagementBaseObject o, string name) => o[name]?.ToString()?.Trim() ?? "";

    public static ulong Number(this ManagementBaseObject o, string name) =>
        o[name] is { } v ? Convert.ToUInt64(v) : 0;

    /// <summary>EDID strings arrive as zero-padded arrays of 16-bit characters.</summary>
    public static string EdidText(this ManagementBaseObject o, string name) =>
        o[name] is ushort[] chars ? new string([.. chars.TakeWhile(c => c != 0).Select(c => (char)c)]).Trim() : "";
}
