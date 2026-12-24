using System.IO;

namespace AllTheSpecs.Services;

public enum Level { Good, Info, Warning, Bad }

public record Finding(Level Level, string Title, string Detail)
{
    public string Word => Level switch { Level.Good => "Tốt", Level.Info => "Lưu ý", Level.Warning => "Cần chú ý", _ => "Xấu" };
}

/// <param name="PeakCpu">Highest temperature since the app started.</param>
public record HealthInput(List<InfoSection> Hardware, List<DiskInfo> Disks, Metrics Now, float? PeakCpu, float? PeakGpu);

/// <summary>Turns raw numbers into plain-language findings.</summary>
public static class Health
{
    public static List<Finding> Check(HealthInput input) =>
    [
        .. input.Disks.SelectMany(Disk), .. FreeSpace(),
        .. Heat("CPU", input.Now.CpuTemp, input.PeakCpu, warm: 85, hot: 95),
        .. input.Now.HasGpu ? Heat("GPU", input.Now.GpuTemp, input.PeakGpu, warm: 80, hot: 87) : [],
        .. Battery(input.Now), .. Memory(input)
    ];

    public static string Verdict(List<Finding> findings)
    {
        int bad = findings.Count(f => f.Level == Level.Bad), warnings = findings.Count(f => f.Level == Level.Warning);
        return findings.Count == 0 ? "Đang đọc số liệu…"
            : bad > 0 ? $"Máy có {bad} vấn đề nghiêm trọng"
            : warnings > 0 ? $"Máy có {warnings} điểm cần chú ý"
            : "Không thấy vấn đề nào ở những phần đã kiểm tra";
    }

    private static IEnumerable<Finding> Disk(DiskInfo d)
    {
        string name = $"Ổ {d.Title}";
        if (!d.HasSmart)
        {
            var level = d.Status.EndsWith("xấu") ? Level.Bad : d.Status.EndsWith("chú ý") ? Level.Warning : Level.Info;
            yield return new(level, name, $"{d.Status}. Chưa đọc được tuổi thọ" +
                (SensorService.IsAdmin ? "; ổ hoặc box USB này không trả lời." : "; hãy chạy với quyền admin để xem đủ."));
            yield break;
        }
        string facts = $"Tuổi thọ còn {d.LifeText}, đã chạy {d.PowerOnHours}, đã ghi {d.HostWrites}.";
        yield return d.Status switch
        {
            "Xấu" => new(Level.Bad, name, $"Ổ tự báo sắp hỏng. Sao lưu dữ liệu ngay và thay ổ. {facts}"),
            "Cần chú ý" => new(Level.Warning, name, $"Ổ đã mòn nhiều hoặc từng có lỗi dữ liệu. Nên sao lưu thường xuyên. {facts}"),
            _ when d.Life < 30 => new(Level.Warning, name, $"Ổ chưa lỗi nhưng đã mòn nhiều. {facts}"),
            _ => new(Level.Good, name, facts)
        };
        if (d.HotMinutes > 0)
            yield return new(d.HotMinutes >= 60 ? Level.Warning : Level.Info, $"{name}: từng quá nóng",
                $"Đã có {d.HotMinutes:N0} phút vượt ngưỡng nhiệt nghiêm trọng của hãng. Hiện tại {d.TemperatureText}. Nên để ổ thoáng hoặc gắn tản nhiệt.");
        if (d.UnsafeShutdowns >= 100)
            yield return new(Level.Info, $"{name}: hay bị ngắt đột ngột",
                $"{d.UnsafeShutdowns:N0} lần mất điện hoặc rút ra khi chưa tắt đúng cách, dễ làm hỏng file.");
    }

    private static IEnumerable<Finding> FreeSpace()
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            double percent;
            string free;
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                percent = 100.0 * drive.AvailableFreeSpace / drive.TotalSize;
                free = Format.Memory((ulong)drive.AvailableFreeSpace);
            }
            catch (IOException) { continue; } // unplugged just now
            if (percent < 10)
                yield return new(percent < 5 ? Level.Bad : Level.Warning, $"Ổ {drive.Name[..2]} sắp đầy", $"Chỉ còn trống {free} ({percent:0} %). Ổ quá đầy sẽ chậm đi.");
        }
    }

    private static IEnumerable<Finding> Heat(string part, float? now, float? peak, int warm, int hot)
    {
        if (now is not float t)
        {
            yield return new(Level.Info, $"Nhiệt độ {part}", "Chưa đọc được" + (SensorService.IsAdmin ? "." : "; hãy chạy với quyền admin."));
            yield break;
        }
        float top = Math.Max(t, peak ?? t);
        string facts = $"Hiện tại {t:0} °C, cao nhất từ lúc mở app {top:0} °C.";
        yield return top >= hot ? new(Level.Warning, $"{part} rất nóng", $"{facts} Nên vệ sinh quạt, thay keo tản nhiệt hoặc kê cao máy.")
            : top >= warm ? new(Level.Info, $"{part} khá nóng", $"{facts} Bình thường khi chơi game hoặc chạy nặng, không bình thường nếu máy đang rảnh.")
            : new(Level.Good, $"Nhiệt độ {part}", facts);
    }

    private static IEnumerable<Finding> Battery(Metrics now)
    {
        if (now.BatteryWear is not float worn) yield break;
        string facts = $"Pin đã chai {worn:0} %, còn chứa được {100 - worn:0} % so với lúc mới.";
        yield return worn >= 40 ? new(Level.Bad, "Pin", $"{facts} Nên thay pin.")
            : worn >= 25 ? new(Level.Warning, "Pin", $"{facts} Thời gian dùng pin sẽ ngắn hơn rõ rệt.")
            : new(Level.Good, "Pin", facts);
    }

    private static IEnumerable<Finding> Memory(HealthInput input)
    {
        if (input.Now.RamLoad is float load)
            yield return load >= 90
                ? new(Level.Warning, "RAM sắp đầy", $"Đang dùng {load:0} %. Đóng bớt ứng dụng hoặc nâng thêm RAM.")
                : new(Level.Good, "RAM", $"Đang dùng {load:0} %.");
        if (input.Hardware.Count(s => s.Title.StartsWith("RAM ·")) == 1)
            yield return new(Level.Info, "Máy chỉ có một thanh RAM", "Nếu còn khe trống, lắp thêm một thanh cùng loại sẽ nhanh hơn, nhất là khi chơi game.");
    }
}
