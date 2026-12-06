using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Insights;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Tests;

public class InsightTests
{
    private static readonly DateTime Day0 = new(2026, 11, 1, 12, 0, 0);

    private static List<SpaceSnapshot> Series(params long[] freeGb) =>
        freeGb.Select((g, i) => new SpaceSnapshot(Day0.AddDays(i), @"C:\", g * ByteSize.GB, 500 * ByteSize.GB)).ToList();

    [Fact]
    public void Forecast_needs_enough_points()
    {
        Assert.Null(SpaceTrendService.Compute(@"C:\", Series(100, 99)));
    }

    [Fact]
    public void Forecast_detects_shrinking_free_space()
    {
        // Losing 2 GB/day with 40 GB left → ~20 days.
        var f = SpaceTrendService.Compute(@"C:\", Series(50, 48, 46, 44, 42, 40));
        Assert.NotNull(f);
        Assert.Equal(-2.0 * ByteSize.GB, f!.BytesPerDay, precision: 0);
        Assert.Equal(20, f.DaysUntilFull);
        Assert.Equal(-10 * ByteSize.GB, f.Change);
        Assert.Equal(5, f.DaysCovered);
    }

    [Fact]
    public void Forecast_ignores_stable_or_growing_drives()
    {
        Assert.Null(SpaceTrendService.Compute(@"C:\", Series(50, 50, 50, 50))!.DaysUntilFull);
        Assert.Null(SpaceTrendService.Compute(@"C:\", Series(40, 45, 50, 55))!.DaysUntilFull);
    }

    [Fact]
    public void Record_keeps_one_snapshot_per_drive_per_day_and_persists()
    {
        using var tmp = new TempDir();
        var file = Path.Combine(tmp.Path, "space.json");
        var svc = new SpaceTrendService(NullLogService.Instance, file);
        var drive = new DriveModel(@"C:\", "C:", "System", "NTFS", DriveType.Fixed, 500 * ByteSize.GB, 100 * ByteSize.GB, true);

        svc.Record(new[] { drive }, Day0);
        svc.Record(new[] { drive with { FreeBytes = 90 * ByteSize.GB } }, Day0.AddHours(3));
        svc.Record(new[] { drive with { FreeBytes = 80 * ByteSize.GB } }, Day0.AddDays(1));

        var history = svc.GetHistory(@"C:\", 30, Day0.AddDays(1));
        Assert.Equal(2, history.Count);
        Assert.Equal(90 * ByteSize.GB, history[0].FreeBytes); // latest reading of day 0 wins

        var reloaded = new SpaceTrendService(NullLogService.Instance, file);
        Assert.Equal(2, reloaded.GetHistory(@"C:\", 30, Day0.AddDays(1)).Count);
    }

    [Fact]
    public void Insights_rank_warnings_first_and_cover_key_facts()
    {
        var settings = new AppSettings { LastScan = null, DryRunMode = true };
        var facts = new InsightFacts
        {
            SystemDrive = new DriveModel(@"C:\", "C:", "System", "NTFS", DriveType.Fixed, 500 * ByteSize.GB, 20 * ByteSize.GB, true),
            RecycleBinBytes = 3 * ByteSize.GB,
            HibernationBytes = 12 * ByteSize.GB,
            WindowsOldExists = true,
            DownloadsPath = @"C:\Users\me\Downloads",
            OldDownloadsBytes = 6 * ByteSize.GB,
            OldDownloadsCount = 42,
            EnabledStartupCount = 15,
        };

        var list = InsightsService.Build(facts, settings, Day0);
        var ids = list.Select(i => i.Id).ToList();

        Assert.Equal("low-space", ids[0]); // 4% free < 10% threshold → warning on top
        Assert.Contains("scan-due", ids);
        Assert.Contains("recycle-bin", ids);
        Assert.Contains("windows-old", ids);
        Assert.Contains("hibernation", ids);
        Assert.Contains("old-downloads", ids);
        Assert.Contains("startup", ids);
        Assert.Contains("schedule", ids);
        Assert.Contains("dry-run", ids);
        Assert.Equal(InsightAction.OpenFolder, list.Single(i => i.Id == "old-downloads").Action);
    }

    [Fact]
    public void Healthy_machine_gets_few_insights()
    {
        var settings = new AppSettings { LastScan = Day0.AddDays(-2) };
        settings.Schedule.Enabled = true;
        var facts = new InsightFacts
        {
            SystemDrive = new DriveModel(@"C:\", "C:", "System", "NTFS", DriveType.Fixed, 500 * ByteSize.GB, 300 * ByteSize.GB, true),
        };
        Assert.Empty(InsightsService.Build(facts, settings, Day0));
    }

    [Fact]
    public void Forecast_insight_replaces_low_space_warning()
    {
        var forecast = SpaceTrendService.Compute(@"C:\", Series(20, 18, 16, 14, 12, 10))!;
        var facts = new InsightFacts
        {
            SystemDrive = new DriveModel(@"C:\", "C:", "System", "NTFS", DriveType.Fixed, 500 * ByteSize.GB, 10 * ByteSize.GB, true),
            Forecast = forecast,
        };
        var list = InsightsService.Build(facts, new AppSettings { LastScan = Day0 }, Day0);
        Assert.Equal("forecast", list[0].Id);
        Assert.Equal(InsightSeverity.Warning, list[0].Severity);
        Assert.DoesNotContain(list, i => i.Id == "low-space");
    }
}
