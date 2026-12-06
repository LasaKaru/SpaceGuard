using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Scheduling;

public interface IScheduleService
{
    DateTime? GetNextRun(ScheduleSettings schedule, DateTime now);
    bool IsDue(ScheduleSettings schedule, DateTime now);
    /// <summary>Creates/updates or removes the Windows Task Scheduler task.</summary>
    Task<(bool Success, string Message)> SyncTaskSchedulerAsync(ScheduleSettings schedule, CancellationToken ct = default);
}

public sealed class ScheduleService : IScheduleService
{
    public const string TaskName = @"SpaceGuard\Scheduled Scan";
    public const string ScheduledArgument = "--scheduled";
    private readonly ILogService _log;

    public ScheduleService(ILogService log) => _log = log;

    public DateTime? GetNextRun(ScheduleSettings s, DateTime now)
    {
        if (!s.Enabled) return null;
        var hour = Math.Clamp(s.Hour, 0, 23);
        var minute = Math.Clamp(s.Minute, 0, 59);
        var reference = s.LastRun is { } last && last > now ? last : now;

        switch (s.Frequency)
        {
            case ScheduleFrequency.Daily:
            {
                var candidate = reference.Date.AddHours(hour).AddMinutes(minute);
                return candidate > reference ? candidate : candidate.AddDays(1);
            }
            case ScheduleFrequency.Weekly:
            {
                var candidate = reference.Date.AddHours(hour).AddMinutes(minute);
                var delta = ((int)s.DayOfWeek - (int)candidate.DayOfWeek + 7) % 7;
                candidate = candidate.AddDays(delta);
                return candidate > reference ? candidate : candidate.AddDays(7);
            }
            default:
            {
                var day = Math.Clamp(s.DayOfMonth, 1, 28);
                var candidate = new DateTime(reference.Year, reference.Month, day, hour, minute, 0, reference.Kind);
                return candidate > reference ? candidate : candidate.AddMonths(1);
            }
        }
    }

    public bool IsDue(ScheduleSettings s, DateTime now)
    {
        if (!s.Enabled) return false;
        if (s.LastRun is null) return GetNextRun(s, now.AddDays(-1)) is { } first && first <= now && first > now.AddHours(-1);
        var next = GetNextRun(s, s.LastRun.Value);
        return next is not null && next <= now;
    }

    public async Task<(bool Success, string Message)> SyncTaskSchedulerAsync(ScheduleSettings s, CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows()) return (false, "Windows only.");
        var schtasks = ProcessRunner.SystemTool("schtasks.exe");

        if (!s.Enabled || !s.UseTaskScheduler)
        {
            await ProcessRunner.RunAsync(schtasks, $"/Delete /F /TN \"{TaskName}\"", TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
            return (true, "Scheduled task removed.");
        }

        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return (false, "Could not determine the application path.");
        var time = $"{Math.Clamp(s.Hour, 0, 23):00}:{Math.Clamp(s.Minute, 0, 59):00}";
        var schedule = s.Frequency switch
        {
            ScheduleFrequency.Daily => "/SC DAILY",
            ScheduleFrequency.Weekly => $"/SC WEEKLY /D {s.DayOfWeek.ToString()[..3].ToUpperInvariant()}",
            _ => $"/SC MONTHLY /D {Math.Clamp(s.DayOfMonth, 1, 28)}",
        };
        var args = $"/Create /F /TN \"{TaskName}\" /TR \"\\\"{exe}\\\" {ScheduledArgument}\" {schedule} /ST {time}";
        var result = await ProcessRunner.RunAsync(schtasks, args, TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
        if (result.Success)
        {
            _log.Info($"Scheduled task registered: {schedule} at {time}.");
            return (true, "Scheduled task registered with Windows Task Scheduler.");
        }

        _log.Warn($"schtasks failed: {result.Output} {result.Error}");
        return (false, "Windows Task Scheduler refused the task. The schedule will still run while SpaceGuard is open in the tray.");
    }
}
