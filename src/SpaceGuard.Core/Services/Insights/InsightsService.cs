using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Drives;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Protection;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Services.Startup;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Insights;

public interface IInsightsService
{
    /// <summary>Gathers cheap facts (no full scan) and turns them into actionable suggestions.</summary>
    Task<IReadOnlyList<Insight>> GetInsightsAsync(CancellationToken ct = default);
}

public sealed class InsightsService : IInsightsService
{
    internal const int OldDownloadDays = 90;

    private readonly IDriveService _drives;
    private readonly ISettingsService _settings;
    private readonly ISpaceTrendService _trend;
    private readonly IStartupService _startup;
    private readonly ILogService _log;

    public InsightsService(IDriveService drives, ISettingsService settings, ISpaceTrendService trend, IStartupService startup, ILogService log)
    {
        _drives = drives;
        _settings = settings;
        _trend = trend;
        _startup = startup;
        _log = log;
    }

    public Task<IReadOnlyList<Insight>> GetInsightsAsync(CancellationToken ct = default) => Task.Run(async () =>
    {
        var facts = await GatherAsync(ct).ConfigureAwait(false);
        return Build(facts, _settings.Current, DateTime.Now);
    }, ct);

    private async Task<InsightFacts> GatherAsync(CancellationToken ct)
    {
        var system = Try(() => _drives.GetSystemDrive());
        var downloads = Try(() => KnownPaths.Downloads);
        long oldBytes = 0;
        var oldCount = 0;
        if (!string.IsNullOrEmpty(downloads) && Directory.Exists(downloads))
        {
            var cutoff = DateTime.UtcNow.AddDays(-OldDownloadDays);
            try
            {
                foreach (var f in FastFileEnumerator.EnumerateFiles(downloads, recurse: true, shouldRecurse: null, searchPattern: null, ct))
                {
                    if (f.LastWriteTimeUtc >= cutoff) continue;
                    oldBytes += f.Length;
                    oldCount++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Warn($"Couldn't measure Downloads: {ex.Message}");
            }
        }

        var startupCount = 0;
        try
        {
            startupCount = (await _startup.GetItemsAsync(ct).ConfigureAwait(false)).Count(i => i.IsEnabled);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"Couldn't read startup items: {ex.Message}");
        }

        var systemRoot = system?.RootPath ?? KnownPaths.SystemDriveRoot;
        return new InsightFacts
        {
            SystemDrive = system,
            RecycleBinBytes = Try(() => RecycleBinNative.Query(null).Bytes),
            HibernationBytes = Try(() =>
            {
                var fi = new FileInfo(Path.Combine(systemRoot, "hiberfil.sys"));
                return fi.Exists ? fi.Length : 0L;
            }),
            WindowsOldExists = Try(() => Directory.Exists(Path.Combine(systemRoot, "Windows.old"))),
            DownloadsPath = downloads,
            OldDownloadsBytes = oldBytes,
            OldDownloadsCount = oldCount,
            EnabledStartupCount = startupCount,
            Forecast = system is null ? null : Try(() => _trend.Forecast(system.RootPath, DateTime.Now)),
        };
    }

    private T? Try<T>(Func<T> f)
    {
        try { return f(); }
        catch (Exception ex)
        {
            _log.Warn($"Insight probe failed: {ex.Message}");
            return default;
        }
    }

    /// <summary>Pure rules: facts + settings → ordered insights (warnings first, then by space involved).</summary>
    internal static IReadOnlyList<Insight> Build(InsightFacts facts, AppSettings settings, DateTime now)
    {
        var list = new List<Insight>();
        var drive = facts.SystemDrive;

        if (facts.Forecast is { DaysUntilFull: { } days } forecast && days <= 60)
        {
            list.Add(new Insight
            {
                Id = "forecast",
                Title = days <= 14 ? $"{forecast.Drive.TrimEnd('\\')} could be full in about {Format(days)}" : $"{forecast.Drive.TrimEnd('\\')} is filling up",
                Message = $"Free space has dropped by about {ByteSize.Format(-forecast.BytesPerDay)} a day. At this rate the drive is full in ~{Format(days)}.",
                Severity = days <= 14 ? InsightSeverity.Warning : InsightSeverity.Suggestion,
                Icon = "Warning",
                Action = InsightAction.OpenSmartClean,
                ActionText = "Free up space",
            });
        }
        else if (drive is not null && drive.FreePercent < settings.Notifications.LowSpaceThresholdPercent)
        {
            list.Add(new Insight
            {
                Id = "low-space",
                Title = $"{drive.Name} is low on space",
                Message = $"Only {ByteSize.Format(drive.FreeBytes)} ({drive.FreePercent:0}%) free. A Quick Safe Scan usually reclaims several GB.",
                Severity = InsightSeverity.Warning,
                Icon = "Warning",
                Action = InsightAction.QuickScan,
                ActionText = "Quick Safe Scan",
            });
        }

        if (settings.LastScan is null || now - settings.LastScan.Value > TimeSpan.FromDays(30))
        {
            list.Add(new Insight
            {
                Id = "scan-due",
                Title = settings.LastScan is null ? "Run your first scan" : "It's been a while since your last scan",
                Message = "A Quick Safe Scan only looks at caches, temp files and logs, and shows you everything before removing anything.",
                Severity = InsightSeverity.Suggestion,
                Icon = "Sparkle",
                Action = InsightAction.QuickScan,
                ActionText = "Quick Safe Scan",
            });
        }

        if (facts.RecycleBinBytes >= 1 * ByteSize.GB)
        {
            list.Add(new Insight
            {
                Id = "recycle-bin",
                Title = $"Recycle Bin holds {ByteSize.Format(facts.RecycleBinBytes)}",
                Message = "Files in the Recycle Bin still use disk space. Review and empty it from Smart Clean.",
                Icon = "Recycle",
                Action = InsightAction.DeepScan,
                ActionText = "Review",
                Bytes = facts.RecycleBinBytes,
            });
        }

        if (facts.WindowsOldExists)
        {
            list.Add(new Insight
            {
                Id = "windows-old",
                Title = "A previous Windows installation is still on disk",
                Message = "Windows.old is often 10–30 GB. Only remove it if you don't plan to roll back the last feature update.",
                Icon = "Windows",
                Action = InsightAction.DeepScan,
                ActionText = "Review",
            });
        }

        if (facts.HibernationBytes >= 4 * ByteSize.GB)
        {
            list.Add(new Insight
            {
                Id = "hibernation",
                Title = $"Hibernation file uses {ByteSize.Format(facts.HibernationBytes)}",
                Message = "If you never hibernate, turning hibernation off removes hiberfil.sys. Fast Startup will be disabled too.",
                Severity = InsightSeverity.Info,
                Icon = "Moon",
                Action = InsightAction.DeepScan,
                ActionText = "Review",
                Bytes = facts.HibernationBytes,
            });
        }

        if (facts.OldDownloadsBytes >= 2 * ByteSize.GB && !string.IsNullOrEmpty(facts.DownloadsPath))
        {
            list.Add(new Insight
            {
                Id = "old-downloads",
                Title = $"{ByteSize.Format(facts.OldDownloadsBytes)} of old downloads",
                Message = $"{facts.OldDownloadsCount:N0} files in Downloads haven't changed in {OldDownloadDays} days. Downloads is protected, so review them yourself.",
                Severity = InsightSeverity.Info,
                Icon = "Folder",
                Action = InsightAction.OpenFolder,
                ActionText = "Open Downloads",
                Target = facts.DownloadsPath,
                Bytes = facts.OldDownloadsBytes,
            });
        }

        if (facts.EnabledStartupCount >= 12)
        {
            list.Add(new Insight
            {
                Id = "startup",
                Title = $"{facts.EnabledStartupCount} apps start with Windows",
                Message = "Turning off apps you don't need at sign-in makes startup faster. It's fully reversible.",
                Severity = InsightSeverity.Info,
                Icon = "Speed",
                Action = InsightAction.OpenOptimize,
                ActionText = "Review startup apps",
            });
        }

        if (!settings.Schedule.Enabled)
        {
            list.Add(new Insight
            {
                Id = "schedule",
                Title = "Keep things tidy automatically",
                Message = "Schedule a weekly scan. SpaceGuard can just notify you, or clean safe categories on its own.",
                Severity = InsightSeverity.Info,
                Icon = "Calendar",
                Action = InsightAction.OpenSettings,
                ActionText = "Set up schedule",
            });
        }

        if (settings.DryRunMode)
        {
            list.Add(new Insight
            {
                Id = "dry-run",
                Title = "Dry-run mode is on",
                Message = "Cleans are only simulated, so no space is actually freed.",
                Severity = InsightSeverity.Info,
                Icon = "Eye",
                Action = InsightAction.OpenSafety,
                ActionText = "Safety Center",
            });
        }

        return list
            .OrderByDescending(i => i.Severity)
            .ThenByDescending(i => i.Bytes)
            .ToList();
    }

    private static string Format(int days) => days == 1 ? "1 day" : days < 60 ? $"{days} days" : $"{days / 30} months";
}
