using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Protection;
using SpaceGuard.Core.Services.Scanning;
using SpaceGuard.Core.Services.Scheduling;
using SpaceGuard.Core.Services.Security;
using SpaceGuard.Core.Services.Settings;

namespace SpaceGuard.Core.Tests;

public class ServiceTests
{
    [Fact]
    public void Password_hash_verifies_and_rejects()
    {
        var svc = new PasswordService();
        var (hash, salt) = svc.Hash("correct horse");
        Assert.True(svc.Verify("correct horse", hash, salt));
        Assert.False(svc.Verify("wrong", hash, salt));
        Assert.False(svc.Verify("correct horse", null, salt));
        Assert.False(svc.Verify("x", "not base64!", "also not"));
    }

    [Fact]
    public void Settings_round_trip_and_export_strips_password()
    {
        using var tmp = new TempDir();
        var svc = new JsonSettingsService(NullLogService.Instance, tmp.Path);
        Assert.NotEmpty(svc.Current.ProtectedRules);
        svc.Update(s =>
        {
            s.Theme = ThemeMode.Light;
            s.PasswordHash = "secret";
            s.PasswordSalt = "salt";
            s.PasswordLockEnabled = true;
            s.NeverClean.Add(@"D:\Keep");
        });

        var reloaded = new JsonSettingsService(NullLogService.Instance, tmp.Path);
        Assert.Equal(ThemeMode.Light, reloaded.Current.Theme);
        Assert.Contains(@"D:\Keep", reloaded.Current.NeverClean);

        var export = Path.Combine(tmp.Path, "export.json");
        reloaded.Export(export);
        var text = File.ReadAllText(export);
        Assert.DoesNotContain("secret", text);

        reloaded.Import(export);
        Assert.Equal("secret", reloaded.Current.PasswordHash); // local password kept
    }

    [Fact]
    public void Corrupt_settings_fall_back_to_defaults()
    {
        using var tmp = new TempDir();
        File.WriteAllText(Path.Combine(tmp.Path, "settings.json"), "{ this is not json");
        var svc = new JsonSettingsService(NullLogService.Instance, tmp.Path);
        Assert.NotEmpty(svc.Current.ProtectedRules);
        Assert.True(File.Exists(Path.Combine(tmp.Path, "settings.json.corrupt")));
    }

    [Fact]
    public void User_deleted_default_rules_are_not_resurrected()
    {
        using var tmp = new TempDir();
        var svc = new JsonSettingsService(NullLogService.Instance, tmp.Path);
        svc.Update(s => s.ProtectedRules.RemoveAll(r => r.Value == "bin"));
        var reloaded = new JsonSettingsService(NullLogService.Instance, tmp.Path);
        Assert.DoesNotContain(reloaded.Current.ProtectedRules, r => r.Value == "bin");
    }

    [Fact]
    public void Schedule_next_run()
    {
        var svc = new ScheduleService(NullLogService.Instance);
        var now = new DateTime(2026, 12, 2, 12, 0, 0); // Wednesday
        Assert.Null(svc.GetNextRun(new ScheduleSettings { Enabled = false }, now));
        Assert.Equal(new DateTime(2026, 12, 3, 9, 0, 0), svc.GetNextRun(new ScheduleSettings { Enabled = true, Frequency = ScheduleFrequency.Daily, Hour = 9 }, now));
        Assert.Equal(new DateTime(2026, 12, 6, 10, 0, 0), svc.GetNextRun(new ScheduleSettings { Enabled = true, Frequency = ScheduleFrequency.Weekly, DayOfWeek = DayOfWeek.Sunday, Hour = 10 }, now));
        Assert.Equal(new DateTime(2027, 1, 1, 8, 0, 0), svc.GetNextRun(new ScheduleSettings { Enabled = true, Frequency = ScheduleFrequency.Monthly, DayOfMonth = 1, Hour = 8 }, now));
    }

    [Fact]
    public void Schedule_is_due_after_interval()
    {
        var svc = new ScheduleService(NullLogService.Instance);
        var s = new ScheduleSettings { Enabled = true, Frequency = ScheduleFrequency.Daily, Hour = 9, LastRun = new DateTime(2026, 12, 1, 9, 0, 0) };
        Assert.False(svc.IsDue(s, new DateTime(2026, 12, 2, 8, 59, 0)));
        Assert.True(svc.IsDue(s, new DateTime(2026, 12, 2, 9, 1, 0)));
    }

    private sealed class FakeProvider : IScanProvider
    {
        private readonly long[] _sizes;
        public FakeProvider(string id, RiskLevel risk, params long[] sizes)
        {
            _sizes = sizes;
            Info = new CategoryInfo { Id = id, Name = id, Description = id, Risk = risk };
        }
        public CategoryInfo Info { get; }
        public bool AppliesTo(ScanContext context) => true;
        public Task<CategoryScanResult> ScanAsync(ScanContext context, CancellationToken ct)
        {
            var r = new CategoryScanResult { Category = Info };
            foreach (var s in _sizes)
            {
                r.Items.Add(new ScanItem { Path = $@"C:\x\{Info.Id}\{s}", CategoryId = Info.Id, Size = s });
                context.ReportFound("x", s);
            }
            return Task.FromResult(r);
        }
    }

    private sealed class ThrowingProvider : IScanProvider
    {
        public CategoryInfo Info { get; } = new() { Id = "boom", Name = "boom", Description = "boom" };
        public bool AppliesTo(ScanContext context) => true;
        public Task<CategoryScanResult> ScanAsync(ScanContext context, CancellationToken ct) => throw new InvalidOperationException("kaput");
    }

    [Fact]
    public async Task Scan_sorts_by_size_isolates_failures_and_honours_quick_mode()
    {
        using var tmp = new TempDir();
        var settings = new JsonSettingsService(NullLogService.Instance, tmp.Path);
        var providers = new IScanProvider[]
        {
            new FakeProvider("small", RiskLevel.Safe, 10),
            new FakeProvider("big", RiskLevel.Safe, 500, 500),
            new FakeProvider("advanced", RiskLevel.Advanced, 10_000),
            new ThrowingProvider(),
        };
        var scan = new ScanService(providers, new ProtectionService(Array.Empty<ProtectedRule>(), Array.Empty<string>()), settings, NullLogService.Instance);

        var progress = new List<ScanProgress>();
        var deep = await scan.ScanAsync(new ScanOptions { Drives = new[] { @"C:\" }, Mode = ScanMode.Deep }, new SyncProgress<ScanProgress>(progress.Add), CancellationToken.None);
        Assert.Equal(new[] { "advanced", "big", "small", "boom" }, deep.Categories.Select(c => c.Category.Id));
        Assert.Equal("kaput", deep.Categories.Single(c => c.Category.Id == "boom").Error);
        Assert.Contains(progress, p => p.CategoriesCompleted == 4);

        var quick = await scan.ScanAsync(new ScanOptions { Drives = new[] { @"C:\" }, Mode = ScanMode.Quick }, null, CancellationToken.None);
        Assert.DoesNotContain(quick.Categories, c => c.Category.Id == "advanced");
    }

    private sealed class SyncProgress<T> : IProgress<T>
    {
        private readonly Action<T> _action;
        public SyncProgress(Action<T> action) => _action = action;
        public void Report(T value) { lock (this) _action(value); }
    }
}
