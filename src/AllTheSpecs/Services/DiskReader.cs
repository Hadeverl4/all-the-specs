using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.Text;

namespace AllTheSpecs.Services;

/// <summary>Lists the drives through Windows, then adds the health data each drive reports itself.</summary>
public static class DiskReader
{
    public static List<DiskInfo> Read() => [.. List().Select(AddHealth)];

    private static List<DiskInfo> List()
    {
        const string scope = @"root\Microsoft\Windows\Storage";
        var letters = Wmi.Query("SELECT * FROM MSFT_Partition", scope)
            .Where(p => p["DriveLetter"] is char c && c > ' ')
            .ToLookup(p => (int)p.Number("DiskNumber"), p => $"{p["DriveLetter"]}:");
        return [.. Wmi.Query("SELECT * FROM MSFT_PhysicalDisk", scope)
            .Select(d => (Disk: d, Number: int.TryParse(d.Text("DeviceId"), out int n) ? n : -1))
            .OrderBy(x => x.Number)
            .Select(x => new DiskInfo(
                x.Number, x.Disk.Text("FriendlyName"),
                x.Disk.Number("BusType") switch { 7 => "USB", 8 => "RAID", 11 => "SATA", 17 => "NVMe", _ => "Khác" },
                Format.DiskSize(x.Disk.Number("Size")), string.Join(" ", letters[x.Number].Order()),
                x.Disk.Text("FirmwareVersion"), x.Disk.Text("SerialNumber"),
                x.Disk.Number("HealthStatus") switch { 0 => "Windows báo tốt", 1 => "Windows báo cần chú ý", 2 => "Windows báo xấu", _ => "Không rõ" },
                null, null, "—", "—", "—", "—", [], false))];
    }

    private static DiskInfo AddHealth(DiskInfo disk)
    {
        if (disk.Bus == "NVMe")
            return Try(disk, readWrite: false, d => Nvme(disk, d.NvmeHealth())) ?? disk;
        if (!SensorService.IsAdmin) return disk;
        if (disk.Bus == "USB")
            return (disk.Model.Contains("RTL921") ? Try(disk, readWrite: true, d => RealtekNvme(disk, d)) : null)
                ?? Try(disk, readWrite: true, d => Ata(disk, d, usb: true)) ?? disk;
        return disk.Bus == "SATA" ? Try(disk, readWrite: true, d => Ata(disk, d, usb: false)) ?? disk : disk;
    }

    /// <summary>Null when the drive does not understand the question; that is normal for many USB bridges.</summary>
    private static DiskInfo? Try(DiskInfo disk, bool readWrite, Func<DiskDevice, DiskInfo?> read)
    {
        try
        {
            using var device = new DiskDevice(disk.Number, readWrite);
            return read(device);
        }
        catch (Exception e) when (e is Win32Exception or IOException) { return null; }
    }

    private static DiskInfo? RealtekNvme(DiskInfo disk, DiskDevice device)
    {
        if (Nvme(disk, device.RealtekNvmeHealth()) is not { } result) return null;
        var id = device.RealtekNvmeIdentify();
        // The bridge hides the real drive behind its own name.
        string model = Ascii(id, 24, 40);
        return model.Length == 0 ? result : result with
        {
            Model = model, Serial = Ascii(id, 4, 20), Firmware = Ascii(id, 64, 8), Bus = "USB (NVMe)"
        };
    }

    private static DiskInfo? Nvme(DiskInfo disk, byte[] log)
    {
        int U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(log.AsSpan(at));
        uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(log.AsSpan(at));
        ulong U64(int at) => BinaryPrimitives.ReadUInt64LittleEndian(log.AsSpan(at));
        int temperature = U16(1) - 273;
        if (temperature is < -40 or > 150) return null; // an empty or foreign answer

        int warning = log[0], spare = log[3], spareLimit = log[4], used = log[5];
        int life = Math.Max(0, 100 - used);
        var rows = new List<SmartRow>();
        void Add(string name, string value) => rows.Add(new($"{rows.Count + 1:X2}", name, "", "", "", value));
        Add("Cảnh báo nghiêm trọng", $"{warning}");
        Add("Nhiệt độ", $"{temperature} °C");
        Add("Vùng dự phòng còn lại", $"{spare} %");
        Add("Ngưỡng vùng dự phòng", $"{spareLimit} %");
        Add("Độ hao mòn đã dùng", $"{used} %");
        Add("Đơn vị dữ liệu đã đọc", $"{U64(32):N0}");
        Add("Đơn vị dữ liệu đã ghi", $"{U64(48):N0}");
        Add("Số lệnh đọc", $"{U64(64):N0}");
        Add("Số lệnh ghi", $"{U64(80):N0}");
        Add("Thời gian bận (phút)", $"{U64(96):N0}");
        Add("Số lần bật nguồn", $"{U64(112):N0}");
        Add("Số giờ hoạt động", $"{U64(128):N0}");
        Add("Số lần tắt đột ngột", $"{U64(144):N0}");
        Add("Lỗi dữ liệu", $"{U64(160):N0}");
        Add("Số mục nhật ký lỗi", $"{U64(176):N0}");
        Add("Thời gian quá ngưỡng ấm (phút)", $"{U32(192):N0}");
        Add("Thời gian quá ngưỡng nóng (phút)", $"{U32(196):N0}");
        for (int i = 0; i < 8; i++)
            if (U16(200 + i * 2) is > 0 and var kelvin) Add($"Cảm biến nhiệt {i + 1}", $"{kelvin - 273} °C");

        return disk with
        {
            Status = warning != 0 || spare < spareLimit ? "Xấu" : life < 10 || U64(160) > 0 ? "Cần chú ý" : "Tốt",
            Temperature = temperature, Life = life,
            PowerOnHours = $"{U64(128):N0} giờ", PowerCycles = $"{U64(112):N0} lần",
            // One unit is 1000 blocks of 512 bytes.
            HostReads = Format.DiskSize(U64(32) * 512_000), HostWrites = Format.DiskSize(U64(48) * 512_000),
            Attributes = rows, HasSmart = true,
            HotMinutes = U32(196), UnsafeShutdowns = U64(144)
        };
    }

    private static DiskInfo? Ata(DiskInfo disk, DiskDevice device, bool usb)
    {
        const byte smart = 0xB0, readData = 0xD0, readThresholds = 0xD1, identify = 0xEC;
        var data = device.Ata(smart, readData, usb);
        if (data.Sum(b => b) % 256 != 0 || data.All(b => b == 0)) return null; // checksum of a real SMART page
        var limits = new Dictionary<byte, byte>();
        try
        {
            var page = device.Ata(smart, readThresholds, usb);
            for (int at = 2; at < 362; at += 12) limits[page[at]] = page[at + 1];
        }
        catch (Exception e) when (e is Win32Exception or IOException) { } // obsolete command, some drives drop it

        var rows = new List<SmartRow>();
        var raw = new Dictionary<byte, ulong>();
        var current = new Dictionary<byte, byte>();
        bool failing = false;
        for (int at = 2; at < 362; at += 12)
        {
            byte id = data[at];
            if (id == 0) continue;
            byte limit = limits.GetValueOrDefault(id);
            raw[id] = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(at + 5)) & 0xFFFF_FFFF_FFFF;
            current[id] = data[at + 3];
            failing |= limit > 0 && data[at + 3] <= limit;
            rows.Add(new($"{id:X2}", AtaName(id), $"{data[at + 3]}", $"{data[at + 4]}", $"{limit}", $"{raw[id]:N0}"));
        }
        if (rows.Count == 0) return null;

        var info = device.Ata(identify, 0, usb);
        string model = Ascii(info, 54, 40, swap: true);
        bool ssd = BinaryPrimitives.ReadUInt16LittleEndian(info.AsSpan(434)) == 1; // nominal rotation rate
        // Makers use different attributes for wear; on these the normalized value is the percentage left.
        int? life = ssd ? new byte[] { 231, 202, 233, 177, 169 }.Where(id => current.GetValueOrDefault(id) is > 0 and <= 100)
            .Select(id => (int?)current[id]).FirstOrDefault() : null;
        bool suspicious = new byte[] { 5, 197, 198 }.Any(id => raw.GetValueOrDefault(id) > 0);
        int? temperature = raw.TryGetValue(194, out ulong t) || raw.TryGetValue(190, out t) ? (int)(t & 0xFF) : null;
        return disk with
        {
            Model = model.Length > 0 ? model : disk.Model,
            Serial = Ascii(info, 20, 20, swap: true), Firmware = Ascii(info, 46, 8, swap: true),
            Bus = usb ? "USB (SATA)" : "SATA",
            Status = failing ? "Xấu" : suspicious || life < 10 ? "Cần chú ý" : "Tốt",
            Temperature = temperature is > 0 and < 120 ? temperature : null, Life = life,
            PowerOnHours = raw.TryGetValue(9, out ulong h) ? $"{h & 0xFFFF_FFFF:N0} giờ" : "—",
            PowerCycles = raw.TryGetValue(12, out ulong c) ? $"{c:N0} lần" : "—",
            Attributes = rows, HasSmart = true
        };
    }

    private static string AtaName(byte id) => id switch
    {
        1 => "Tỉ lệ lỗi đọc", 3 => "Thời gian khởi động đĩa", 4 => "Số lần quay/dừng", 5 => "Sector đã thay thế",
        7 => "Tỉ lệ lỗi tìm track", 9 => "Số giờ hoạt động", 10 => "Số lần thử quay lại", 12 => "Số lần bật nguồn",
        169 => "Tuổi thọ còn lại", 173 => "Số lần xóa trung bình", 174 => "Số lần tắt đột ngột", 177 => "Cân bằng hao mòn",
        187 => "Lỗi không sửa được", 188 => "Lệnh quá thời gian", 190 => "Nhiệt độ luồng khí", 192 => "Số lần tắt khẩn cấp",
        193 => "Số lần hạ/nâng đầu đọc", 194 => "Nhiệt độ", 196 => "Số lần thay sector", 197 => "Sector chờ xử lý",
        198 => "Sector không sửa được", 199 => "Lỗi CRC (cáp)", 202 => "Tuổi thọ còn lại", 231 => "Tuổi thọ còn lại",
        233 => "Chỉ số hao mòn", 241 => "Tổng đã ghi (thô)", 242 => "Tổng đã đọc (thô)", _ => "Riêng của hãng"
    };

    private static string Ascii(byte[] data, int at, int length, bool swap = false)
    {
        var bytes = data[at..(at + length)];
        if (swap) // ATA strings store each pair of characters in reverse
            for (int i = 0; i < length; i += 2) (bytes[i], bytes[i + 1]) = (bytes[i + 1], bytes[i]);
        return Encoding.ASCII.GetString(bytes).Trim('\0', ' ');
    }
}
