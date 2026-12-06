using SpaceGuard.Core.Services.Drives;
using SpaceGuard.Core.Services.Insights;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Scheduling;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Utilities;
using SpaceGuard.ViewModels.Abstractions;

namespace SpaceGuard.ViewModels.Infrastructure;

/// <summary>
/// Runs while SpaceGuard lives in the tray: fires the in-app schedule (when Windows Task
/// Scheduler isn't used) and warns once a day when the system drive runs low.
/// </summary>
public sealed class BackgroundMonitor : IDisposable
{
    private readonly ISettingsService _settings;
    private readonly IScheduleService _schedule;
    private readonly IScheduledCleanupRunner _runner;
    private readonly IDriveService _drives;
    private readonly INotificationService _notifications;
    private readonly ILogService _log;
    private readonly ISpaceTrendService _trend;
    private CancellationTokenSource? _cts;
    private DateTime _lastLowSpaceWarning = DateTime.MinValue;
    private bool _running;

    public BackgroundMonitor(ISettingsService settings, IScheduleService schedule, IScheduledCleanupRunner runner, IDriveService drives,
        INotificationService notifications, ILogService log, ISpaceTrendService trend)
    {
        _trend = trend;
        _settings = settings;
        _schedule = schedule;
        _runner = runner;
        _drives = drives;
        _notifications = notifications;
        _log = log;
    }

    public void Start()
    {
        if (_cts is not null) return;
        _cts = new CancellationTokenSource();
        _ = LoopAsync(_cts.Token);
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            await TickAsync(ct);
            while (await timer.WaitForNextTickAsync(ct)) await TickAsync(ct);
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        try
        {
            CheckLowSpace();
            _trend.Record(_drives.GetDrives(), DateTime.Now);
            var s = _settings.Current;
            // When the Windows task is registered it launches us with --scheduled; don't double-run.
            if (!_running && !s.Schedule.UseTaskScheduler && _schedule.IsDue(s.Schedule, DateTime.Now))
                await RunScheduledAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Error("Background monitor tick failed.", ex);
        }
    }

    public async Task RunScheduledAsync(CancellationToken ct)
    {
        if (_running) return;
        _running = true;
        try
        {
            var summary = await _runner.RunAsync(ct);
            if (_settings.Current.Notifications.OnScheduledScan)
            {
                if (summary.Cleaned)
                    _notifications.Notify("Scheduled clean finished", $"{ByteSize.Format(summary.FreedBytes)} freed safely.", NotificationKind.Success);
                else if (summary.ReclaimableBytes > 50 * ByteSize.MB)
                    _notifications.Notify("Space can be freed", $"{ByteSize.Format(summary.ReclaimableBytes)} of safe-to-remove files found. Open SpaceGuard to review.",
                        NotificationKind.Info, new NotificationButton("Review", NotificationActions.SmartClean));
            }
        }
        finally
        {
            _running = false;
        }
    }

    private void CheckLowSpace()
    {
        var n = _settings.Current.Notifications;
        if (!n.LowSpaceWarning || DateTime.Now - _lastLowSpaceWarning < TimeSpan.FromHours(24)) return;
        var system = _drives.GetSystemDrive();
        if (system is null || system.FreePercent >= n.LowSpaceThresholdPercent) return;
        _lastLowSpaceWarning = DateTime.Now;
        _notifications.Notify($"{system.Name} is running low", $"Only {ByteSize.Format(system.FreeBytes)} free. Run a Quick Safe Scan to reclaim space.", NotificationKind.Warning,
            new NotificationButton("Quick scan", NotificationActions.QuickScan));
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
    }
}
