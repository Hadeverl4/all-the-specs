using System.Management;
using Microsoft.Win32;

namespace AllTheSpecs.Services;

/// <summary>Specs that do not change while the app runs.</summary>
public static class HardwareInfo
{
    public static List<InfoSection> Read()
    {
        var sections = new List<InfoSection>();
        // One failing section must not hide the others.
        foreach (var (title, read) in new (string, Func<IEnumerable<InfoSection>>)[]
                 {
                     ("Hệ thống", Machine), ("CPU", Cpu), ("RAM", Memory), ("Mainboard", Board),
                     ("GPU", Gpu), ("Màn hình", Displays)
                 })
        {
            try { sections.AddRange(read()); }
            catch (Exception e) { sections.Add(new(title, [new("Lỗi khi đọc", e.Message)])); }
        }
        return sections;
    }

    private static InfoSection Section(string title, params (string Label, string Value)[] rows) =>
        new(title, [.. rows.Where(r => r.Value.Length > 0).Select(r => new InfoRow(r.Label, r.Value))]);

    private static IEnumerable<InfoSection> Machine()
    {
        var cs = Wmi.Query("SELECT Manufacturer, Model, TotalPhysicalMemory FROM Win32_ComputerSystem").FirstOrDefault();
        var os = Wmi.Query("SELECT Caption, Version, OSArchitecture, InstallDate FROM Win32_OperatingSystem").FirstOrDefault();
        yield return Section("Hệ thống",
            ("Máy", cs is null ? "" : $"{cs.Text("Manufacturer")} {cs.Text("Model")}".Trim()),
            ("Windows", os is null ? "" : $"{os.Text("Caption")} ({os.Text("OSArchitecture")})"),
            ("Phiên bản", os?.Text("Version") ?? ""),
            ("Ngày cài Windows", Date(os, "InstallDate")),
            ("RAM Windows dùng được", cs is null ? "" : Format.Memory(cs.Number("TotalPhysicalMemory"))));
    }

    private static IEnumerable<InfoSection> Cpu()
    {
        var details = CpuDetails.Read();
        foreach (var cpu in Wmi.Query("SELECT * FROM Win32_Processor"))
        {
            string cores = cpu.Text("NumberOfCores");
            if (details.ECores > 0) cores += $" ({details.PCores} P-core + {details.ECores} E-core)";
            var section = Section("CPU",
                ("Tên", cpu.Text("Name")),
                ("Tên mã", details.CodeName),
                ("Số nhân", cores),
                ("Số luồng", cpu.Text("NumberOfLogicalProcessors")),
                ("Xung cơ bản", $"{cpu.Text("MaxClockSpeed")} MHz"),
                ("Socket", cpu.Text("SocketDesignation")),
                ("Nhận dạng", details.Signature));
            section.Rows.AddRange(details.Caches.OrderBy(c => c.Key).Select(c => new InfoRow($"Cache {c.Key}", Format.Cache(c.Value))));
            section.Rows.Add(new("Tập lệnh", details.Instructions));
            yield return section;
        }
    }

    private static IEnumerable<InfoSection> Memory()
    {
        var modules = Wmi.Query("SELECT * FROM Win32_PhysicalMemory");
        var arrays = Wmi.Query("SELECT * FROM Win32_PhysicalMemoryArray");
        ulong total = modules.Aggregate(0UL, (sum, m) => sum + m.Number("Capacity"));
        ulong slots = arrays.Aggregate(0UL, (sum, a) => sum + a.Number("MemoryDevices"));
        ulong maxKb = arrays.Aggregate(0UL, (sum, a) => sum + a.Number("MaxCapacityEx"));
        yield return Section("RAM",
            ("Tổng dung lượng", Format.Memory(total)),
            ("Số thanh", slots > 0 ? $"{modules.Count} / {slots} khe" : $"{modules.Count}"),
            ("Tối đa theo BIOS", maxKb > 0 ? Format.Memory(maxKb * 1024) : ""));

        foreach (var m in modules)
        {
            string type = m.Number("SMBIOSMemoryType") switch
            {
                24 => "DDR3", 26 => "DDR4", 29 => "LPDDR3", 30 => "LPDDR4", 34 => "DDR5", 35 => "LPDDR5",
                var n => $"Loại {n}"
            };
            string form = m.Number("FormFactor") switch { 8 => " DIMM", 12 => " SODIMM", _ => "" };
            ulong mv = m.Number("ConfiguredVoltage");
            yield return Section($"RAM · {m.Text("DeviceLocator")}",
                ("Dung lượng", Format.Memory(m.Number("Capacity"))),
                ("Loại", type + form),
                ("Tốc độ đang chạy", $"{m.Text("ConfiguredClockSpeed")} MT/s"),
                ("Tốc độ tối đa", $"{m.Text("Speed")} MT/s"),
                ("Hãng", m.Text("Manufacturer")),
                ("Mã linh kiện", m.Text("PartNumber")),
                ("Điện áp", mv > 0 ? $"{mv / 1000.0:0.0##} V" : ""));
        }
    }

    private static IEnumerable<InfoSection> Board()
    {
        var board = Wmi.Query("SELECT Manufacturer, Product, Version FROM Win32_BaseBoard").FirstOrDefault();
        var bios = Wmi.Query("SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").FirstOrDefault();
        yield return Section("Mainboard",
            ("Hãng", board?.Text("Manufacturer") ?? ""),
            ("Model", board?.Text("Product") ?? ""),
            ("Phiên bản", board?.Text("Version") ?? ""),
            ("Hãng BIOS", bios?.Text("Manufacturer") ?? ""),
            ("Phiên bản BIOS", bios?.Text("SMBIOSBIOSVersion") ?? ""),
            ("Ngày BIOS", Date(bios, "ReleaseDate")));
    }

    private static IEnumerable<InfoSection> Gpu()
    {
        var vram = VramByName();
        foreach (var gpu in Wmi.Query("SELECT * FROM Win32_VideoController"))
        {
            // Virtual display adapters (Parsec, RDP...) are not on the PCI bus.
            if (!gpu.Text("PNPDeviceID").StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase)) continue;
            string name = gpu.Text("Name");
            yield return Section($"GPU · {name}",
                ("Tên", name),
                ("Bộ nhớ", vram.TryGetValue(name, out ulong bytes) ? Format.Memory(bytes) : ""),
                ("Driver", gpu.Text("DriverVersion")),
                ("Ngày driver", Date(gpu, "DriverDate")));
        }
    }

    /// <summary>Win32_VideoController.AdapterRAM stops at 4 GB, so read the 64-bit registry value.</summary>
    private static Dictionary<string, ulong> VramByName()
    {
        var result = new Dictionary<string, ulong>();
        using var root = Registry.LocalMachine.OpenSubKey(
            @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        if (root is null) return result;
        foreach (string sub in root.GetSubKeyNames().Where(n => n.All(char.IsDigit)))
        {
            using var key = root.OpenSubKey(sub);
            if (key?.GetValue("DriverDesc") is string name && key.GetValue("HardwareInformation.qwMemorySize") is long and > 0 and var size)
                result[name] = (ulong)size;
        }
        return result;
    }

    private static IEnumerable<InfoSection> Displays()
    {
        var sizes = Wmi.Query("SELECT * FROM WmiMonitorBasicDisplayParams", @"root\wmi")
            .ToDictionary(s => s.Text("InstanceName"));
        foreach (var m in Wmi.Query("SELECT * FROM WmiMonitorID WHERE Active = TRUE", @"root\wmi"))
        {
            string panel = m.EdidText("ManufacturerName") + m.EdidText("ProductCodeID");
            string name = m.EdidText("UserFriendlyName");
            string size = "";
            if (sizes.TryGetValue(m.Text("InstanceName"), out var s))
            {
                double w = s.Number("MaxHorizontalImageSize"), h = s.Number("MaxVerticalImageSize");
                if (w > 0 && h > 0) size = $"khoảng {Math.Sqrt(w * w + h * h) / 2.54:0.0} inch ({w} × {h} cm)";
            }
            yield return Section($"Màn hình · {(name.Length > 0 ? name : panel)}",
                ("Mã tấm nền", panel),
                ("Kích thước", size),
                ("Năm sản xuất", m.Number("YearOfManufacture") is > 0 and var y ? $"{y}" : ""));
        }
    }

    private static string Date(ManagementBaseObject? o, string name) =>
        o?.Text(name) is { Length: > 0 } text ? ManagementDateTimeConverter.ToDateTime(text).ToString("dd/MM/yyyy") : "";
}
