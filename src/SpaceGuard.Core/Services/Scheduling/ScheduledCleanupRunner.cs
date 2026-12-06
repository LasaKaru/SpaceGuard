using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Services.Drives;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Scanning;
using SpaceGuard.Core.Services.Settings;

namespace SpaceGuard.Core.Services.Scheduling;

public sealed record ScheduledRunSummary(long ReclaimableBytes, long FreedBytes, int ItemsRemoved, bool Cleaned, string Message);

public interface IScheduledCleanupRunner
{
    Task<ScheduledRunSummary> RunAsync(CancellationToken ct);
}

/// <summary>
/// The unattended run. Only Safe categories are ever considered. It deletes something only when
/// the user explicitly chose "Clean Safe categories" in the schedule settings; otherwise it just
/// scans and reports.
/// </summary>
public sealed class ScheduledCleanupRunner : IScheduledCleanupRunner
{
    private readonly IScanService _scan;
    private readonly ICleaningService _cleaning;
    private readonly ISettingsService _settings;
    private readonly IHistoryService _history;
    private readonly IDriveService _drives;
    private readonly ILogService _log;

    public ScheduledCleanupRunner(IScanService scan, ICleaningService cleaning, ISettingsService settings, IHistoryService history, IDriveService drives, ILogService log)
    {
        _scan = scan;
        _cleaning = cleaning;
        _settings = settings;
        _history = history;
        _drives = drives;
        _log = log;
    }

    public async Task<ScheduledRunSummary> RunAsync(CancellationToken ct)
    {
        var s = _settings.Current;
        var drives = s.DefaultDrives.Count > 0
            ? s.DefaultDrives
            : _drives.GetDrives().Where(d => d.IsSystemDrive).Select(d => d.RootPath).ToList();

        var safeIds = _scan.Categories
            .Where(c => c.Risk == RiskLevel.Safe && c.SelectedByDefault && !s.DisabledCategories.Contains(c.Id))
            .Select(c => c.Id)
            .ToList();

        var result = await _scan.ScanAsync(new ScanOptions { Drives = drives, CategoryIds = safeIds, Mode = ScanMode.Quick }, null, ct).ConfigureAwait(false);
        _settings.Update(x =>
        {
            x.LastScan = DateTime.Now;
            x.LastScanReclaimableBytes = result.TotalBytes;
            x.Schedule.LastRun = DateTime.Now;
        });

        if (s.Schedule.Action != ScheduleAction.CleanSafeCategories || result.TotalBytes == 0)
            return new ScheduledRunSummary(result.TotalBytes, 0, 0, false, "Scheduled scan finished.");

        var items = result.Categories.SelectMany(c => c.Items).Where(i => i.IsActionable && i.Action == ItemActionKind.DeleteFile).ToList();
        var clean = await _cleaning.CleanAsync(items, new CleanOptions
        {
            Mode = s.UseRecycleBinForSystemCleanup ? DeleteMode.RecycleBin : DeleteMode.Permanent,
            DryRun = s.DryRunMode,
            PruneRoots = result.Categories.SelectMany(c => c.PruneRoots).ToList(),
        }, null, ct).ConfigureAwait(false);

        _history.Add(new HistoryEntry
        {
            FreedBytes = clean.FreedBytes,
            ItemsRemoved = clean.RemovedCount,
            ItemsFailed = clean.FailedCount,
            Kind = "Scheduled clean",
            Drives = string.Join(", ", drives),
            DryRun = clean.DryRun,
            Scheduled = true,
            DurationSeconds = clean.Duration.TotalSeconds,
        });
        _log.Info($"Scheduled clean freed {clean.FreedBytes} bytes.");
        return new ScheduledRunSummary(result.TotalBytes, clean.FreedBytes, clean.RemovedCount, true, "Scheduled clean finished.");
    }
}
