using System.Net;
using System.Text;

namespace AllTheSpecs.Services;

/// <summary>Reports to save or share. They leave out serial numbers.</summary>
public static class Report
{
    /// <summary>Reads everything afresh, for the command line.</summary>
    public static string Build(bool html)
    {
        using var service = new SensorService();
        service.Open();
        service.Read();
        Thread.Sleep(1000); // load and power sensors need two samples
        var sensors = service.Read();
        var now = Metrics.From(sensors, DateTime.Now);
        var input = new HealthInput(HardwareInfo.Read(), DiskReader.Read(), now, now.CpuTemp, now.GpuTemp);
        return html ? Html(input) : Text(input, sensors);
    }

    public static string Html(HealthInput input)
    {
        static string E(string text) => WebUtility.HtmlEncode(text);
        static string Table(IEnumerable<InfoRow> rows) =>
            "<table>" + string.Concat(rows.Select(r => $"<tr><th>{E(r.Label)}</th><td>{E(r.Value)}</td></tr>")) + "</table>";

        var findings = Health.Check(input);
        var body = new StringBuilder();
        string machine = input.Hardware.FirstOrDefault(s => s.Title == "Hệ thống")?.Rows.FirstOrDefault()?.Value ?? "Máy tính";
        body.Append($"<h1>Báo cáo sức khỏe máy</h1><p class=muted>{E(machine)} · {DateTime.Now:dd/MM/yyyy HH:mm}</p>");
        body.Append($"<h2>{E(Health.Verdict(findings))}</h2><ul class=findings>");
        foreach (var f in findings.OrderByDescending(f => f.Level))
            body.Append($"<li class={f.Level}><b class=tag>{E(f.Word)}</b><div><b>{E(f.Title)}</b><br>{E(f.Detail)}</div></li>");
        body.Append("</ul>");
        foreach (var d in input.Disks)
            body.Append($"<h3>{E($"Ổ {d.Title}")}</h3>").Append(Table(
            [
                new("Tình trạng", d.Status), new("Tuổi thọ còn lại", d.LifeText), new("Nhiệt độ", d.TemperatureText),
                new("Dung lượng", d.Size), new("Kết nối", d.Bus), new("Đã chạy", d.PowerOnHours), new("Số lần bật", d.PowerCycles),
                new("Tổng đã ghi", d.HostWrites), new("Tổng đã đọc", d.HostReads)
            ]));
        foreach (var section in input.Hardware) body.Append($"<h3>{E(section.Title)}</h3>").Append(Table(section.Rows));
        body.Append("<p class=muted>Báo cáo chỉ dựa trên số liệu phần cứng tự báo. Màn hình, bàn phím, loa, cổng cắm và vỏ máy cần kiểm tra bằng tay. Số serial không được ghi vào đây.</p>");

        return $$"""
            <!DOCTYPE html>
            <html lang="vi"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Báo cáo sức khỏe máy</title>
            <style>
            :root { color-scheme: light dark; --ink: light-dark(#191919, #efefef); --muted: light-dark(#666, #9c9c9c); --line: light-dark(#e7e7e7, #303030) }
            body { font: 15px/1.5 "Segoe UI", system-ui, sans-serif; color: var(--ink); max-width: 760px; margin: 32px auto; padding: 0 16px }
            h1 { font-size: 26px; margin: 0 } h2 { font-size: 20px; margin: 24px 0 8px } h3 { font-size: 16px; margin: 28px 0 6px }
            .muted { color: var(--muted) } ul { list-style: none; padding: 0; margin: 0 }
            li { display: flex; gap: 14px; padding: 10px 0; border-top: 1px solid var(--line); break-inside: avoid }
            .tag { flex: 0 0 84px; height: 24px; font-size: 13px; line-height: 24px; text-align: center; border-radius: 4px; background: var(--line) }
            .Warning .tag { background: #fbb315; color: #0b0b0b } .Bad .tag { background: #c52f30; color: #fff } .Good .tag { background: #006c10; color: #fff }
            table { width: 100%; border-collapse: collapse; break-inside: avoid } th, td { text-align: left; vertical-align: top; padding: 5px 0; border-top: 1px solid var(--line) }
            th { width: 210px; font-weight: normal; color: var(--muted) }
            </style></head><body>{{body}}</body></html>
            """;
    }

    private static string Text(HealthInput input, List<SensorReading> sensors)
    {
        static string YesNo(bool value) => value ? "có" : "không";
        var text = new StringBuilder();
        text.AppendLine($"All The Specs · {DateTime.Now:dd/MM/yyyy HH:mm} · quyền admin: {YesNo(SensorService.IsAdmin)} · PawnIO: {YesNo(SensorService.HasDriver)}");
        var findings = Health.Check(input);
        text.AppendLine().AppendLine($"[{Health.Verdict(findings)}]");
        foreach (var f in findings) text.AppendLine($"  ({f.Word}) {f.Title}: {f.Detail}");
        foreach (var section in input.Hardware)
        {
            text.AppendLine().AppendLine($"[{section.Title}]");
            foreach (var row in section.Rows) text.AppendLine($"  {row.Label}: {row.Value}");
        }
        foreach (var d in input.Disks)
        {
            text.AppendLine().AppendLine($"[Ổ {d.Number} · {d.Title}]");
            text.AppendLine($"  {d.Bus}, {d.Size}, firmware {d.Firmware}, tình trạng: {d.Status}");
            text.AppendLine($"  Nhiệt độ {d.TemperatureText}, tuổi thọ {d.LifeText}, chạy {d.PowerOnHours}, bật {d.PowerCycles}, đọc {d.HostReads}, ghi {d.HostWrites}");
            foreach (var a in d.Attributes) text.AppendLine($"    {a.Id} {a.Name} | {a.Current} | {a.Worst} | {a.Threshold} | {a.Raw}");
        }
        foreach (var group in sensors.Where(s => !s.IsAdvanced).GroupBy(s => s.Hardware))
        {
            text.AppendLine().AppendLine($"[Cảm biến · {group.Key}]");
            foreach (var s in group) text.AppendLine($"  {Format.SensorType(s.Type)} · {s.Name}: {Format.Sensor(s.Type, s.Value)}");
        }
        return text.ToString();
    }
}
