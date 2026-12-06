using System.Globalization;
using System.Net;
using System.Text;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Reports;

public interface IReportService
{
    /// <summary>Writes a scan report; format follows the extension (.html or .csv).</summary>
    void ExportScan(ScanResult scan, string path);
    void ExportClean(CleanResult clean, string path);
    void ExportHistory(IEnumerable<HistoryEntry> history, string path);
    void ExportFileList(IEnumerable<(string Path, long Size, DateTime Modified)> files, string title, string path);
}

public sealed class ReportService : IReportService
{
    public void ExportScan(ScanResult scan, string path)
    {
        if (IsCsv(path))
        {
            var sb = new StringBuilder("Category,Risk,Path,Size (bytes),Size,Last modified\r\n");
            foreach (var c in scan.Categories)
                foreach (var i in c.Items)
                    sb.AppendLine(Csv(c.Category.Name, c.Category.Risk.ToString(), i.DisplayName is null ? i.Path : $"{i.DisplayName} ({i.Path})", i.Size.ToString(CultureInfo.InvariantCulture), ByteSize.Format(i.Size), Date(i.LastModifiedUtc)));
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            return;
        }

        var rows = new StringBuilder();
        foreach (var c in scan.Categories)
            rows.Append($"<tr><td>{H(c.Category.Name)}</td><td><span class='risk {c.Category.Risk}'>{c.Category.Risk}</span></td><td class='num'>{c.ItemCount:N0}</td><td class='num'>{ByteSize.Format(c.TotalBytes)}</td></tr>");
        var body = $"""
            <h1>SpaceGuard scan report</h1>
            <p class='meta'>{scan.CompletedAt:f} · Drives: {H(string.Join(", ", scan.Drives))} · Duration {scan.Duration.TotalSeconds:0.0}s</p>
            <div class='hero'><div><span>{ByteSize.Format(scan.TotalBytes)}</span>reclaimable</div><div><span>{scan.TotalItems:N0}</span>items</div></div>
            <table><thead><tr><th>Category</th><th>Risk</th><th class='num'>Items</th><th class='num'>Size</th></tr></thead><tbody>{rows}</tbody></table>
            <p class='meta'>Nothing is deleted without your confirmation. Protected folders are never included.</p>
            """;
        File.WriteAllText(path, Html("SpaceGuard scan report", body), Encoding.UTF8);
    }

    public void ExportClean(CleanResult clean, string path)
    {
        if (IsCsv(path))
        {
            var sb = new StringBuilder("Status,Path,Freed (bytes),Message\r\n");
            foreach (var o in clean.Outcomes)
                sb.AppendLine(Csv(o.Status.ToString(), o.Item.Path, o.FreedBytes.ToString(CultureInfo.InvariantCulture), o.Message ?? string.Empty));
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            return;
        }

        var rows = new StringBuilder();
        foreach (var o in clean.Outcomes.Where(o => o.Status is ItemStatus.Failed or ItemStatus.Skipped).Take(500))
            rows.Append($"<tr><td>{o.Status}</td><td>{H(o.Item.Path)}</td><td>{H(o.Message ?? string.Empty)}</td></tr>");
        var body = $"""
            <h1>SpaceGuard cleaning report{(clean.DryRun ? " (simulation)" : string.Empty)}</h1>
            <p class='meta'>{DateTime.Now:f} · Duration {clean.Duration.TotalSeconds:0.0}s</p>
            <div class='hero'><div><span>{ByteSize.Format(clean.FreedBytes)}</span>{(clean.DryRun ? "would be freed" : "freed")}</div><div><span>{clean.RemovedCount:N0}</span>items</div><div><span>{clean.FailedCount + clean.SkippedCount:N0}</span>skipped / in use</div></div>
            <h2>Items not removed</h2>
            <table><thead><tr><th>Status</th><th>Path</th><th>Reason</th></tr></thead><tbody>{rows}</tbody></table>
            """;
        File.WriteAllText(path, Html("SpaceGuard cleaning report", body), Encoding.UTF8);
    }

    public void ExportHistory(IEnumerable<HistoryEntry> history, string path)
    {
        var sb = new StringBuilder("Date,Kind,Drives,Freed (bytes),Freed,Items removed,Items failed,Simulation,Scheduled\r\n");
        foreach (var h in history)
            sb.AppendLine(Csv(h.Date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), h.Kind, h.Drives, h.FreedBytes.ToString(CultureInfo.InvariantCulture), ByteSize.Format(h.FreedBytes), h.ItemsRemoved.ToString(CultureInfo.InvariantCulture), h.ItemsFailed.ToString(CultureInfo.InvariantCulture), h.DryRun ? "yes" : "no", h.Scheduled ? "yes" : "no"));
        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
    }

    public void ExportFileList(IEnumerable<(string Path, long Size, DateTime Modified)> files, string title, string path)
    {
        var sb = new StringBuilder($"# {title}\r\nPath,Size (bytes),Size,Last modified\r\n");
        foreach (var f in files)
            sb.AppendLine(Csv(f.Path, f.Size.ToString(CultureInfo.InvariantCulture), ByteSize.Format(f.Size), Date(f.Modified)));
        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
    }

    private static bool IsCsv(string path) => path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);
    private static string Date(DateTime utc) => utc == DateTime.MinValue ? string.Empty : utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    private static string H(string s) => WebUtility.HtmlEncode(s);

    internal static string Csv(params string[] values) =>
        string.Join(',', values.Select(v => v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v));

    private static string Html(string title, string body) => $$"""
        <!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><title>{{H(title)}}</title>
        <style>
        body{font-family:'Segoe UI',system-ui,sans-serif;background:#0f172a;color:#e2e8f0;margin:0;padding:40px;}
        h1{font-weight:600;margin:0 0 4px} h2{font-weight:600;margin-top:32px}
        .meta{color:#94a3b8}
        .hero{display:flex;gap:16px;margin:24px 0}
        .hero div{background:#1e293b;border-radius:12px;padding:16px 24px;color:#94a3b8}
        .hero span{display:block;font-size:28px;font-weight:600;color:#60a5fa}
        table{width:100%;border-collapse:collapse;background:#1e293b;border-radius:12px;overflow:hidden}
        th,td{padding:10px 14px;text-align:left;border-bottom:1px solid #334155;font-size:14px;word-break:break-all}
        th{color:#94a3b8;font-weight:600} .num{text-align:right}
        .risk{padding:2px 8px;border-radius:999px;font-size:12px}
        .Safe{background:#14532d;color:#86efac}.Review{background:#713f12;color:#fde68a}.Advanced{background:#7f1d1d;color:#fca5a5}
        footer{margin-top:40px;padding-top:16px;border-top:1px solid #334155;color:#64748b;font-size:13px}
        footer a{color:#60a5fa;text-decoration:none}
        </style></head><body>{{body}}
        <footer>Generated by {{Brand.Product}}, a product by {{Brand.Company}} ·
        <a href="{{Brand.Website}}">{{Brand.Website.Replace("https://", "").TrimEnd('/')}}</a> ·
        <a href="mailto:{{Brand.SupportEmail}}">{{Brand.SupportEmail}}</a></footer></body></html>
        """;
}
