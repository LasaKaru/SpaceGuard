using Microsoft.Extensions.DependencyInjection;
using SpaceGuard.Cli;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Services.Drives;
using SpaceGuard.Core.Services.Duplicates;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Protection;
using SpaceGuard.Core.Services.Scanning;
using SpaceGuard.Core.Services.Settings;

namespace SpaceGuard.Core.Tests;

public class CliArgsTests
{
    [Fact]
    public void Parses_commands_positionals_and_options()
    {
        var a = CliArgs.Parse(new[] { "Protect", "check", @"C:\x", "--json", "-n", "5", "--min=2GB", "-d", "C:", "--drive", "D:,E:" });

        Assert.Equal("protect", a.Command);
        Assert.Equal(new[] { "check", @"C:\x" }, a.Positionals);
        Assert.True(a.Flag("json"));
        Assert.Equal(5, a.GetInt("top", 0));
        Assert.Equal(2L * 1024 * 1024 * 1024, a.GetSize("min", 0));
        Assert.Equal(new[] { "C:", "D:", "E:" }, a.GetAll("drive"));
        Assert.Empty(a.Errors);
    }

    [Fact]
    public void Missing_value_is_an_error()
    {
        var a = CliArgs.Parse(new[] { "large", "--min" });
        Assert.Single(a.Errors);
    }

    [Theory]
    [InlineData("1024", 1024L)]
    [InlineData("1KB", 1024L)]
    [InlineData("1.5 MB", 1572864L)]
    [InlineData("2g", 2147483648L)]
    [InlineData("750k", 768000L)]
    public void Parses_sizes(string text, long expected) => Assert.Equal(expected, CliArgs.ParseSize(text));

    [Theory]
    [InlineData("")]
    [InlineData("big")]
    [InlineData("-5MB")]
    [InlineData("5PB")]
    public void Rejects_bad_sizes(string text) => Assert.Null(CliArgs.ParseSize(text));

    [Theory]
    [InlineData("c", @"C:\")]
    [InlineData("d:", @"D:\")]
    [InlineData(@"e:\", @"E:\")]
    [InlineData(@"C:\Users", @"C:\Users")]
    public void Normalizes_drives(string input, string expected) => Assert.Equal(expected, CliArgs.NormalizeDrive(input));
}

public class CliAppTests
{
    private sealed class FakeSettings : ISettingsService
    {
        public AppSettings Current { get; } = new();
        public event EventHandler<AppSettings>? Changed { add { } remove { } }
        public void Save() { }
        public void Update(Action<AppSettings> mutate) => mutate(Current);
        public void Export(string path) { }
        public void Import(string path) { }
        public void ResetToDefaults() { }
        public string DataFolder => Path.GetTempPath();
    }

    private sealed class FakeHistory : IHistoryService
    {
        public List<HistoryEntry> Added { get; } = new();
        public IReadOnlyList<HistoryEntry> Entries => Added;
        public event EventHandler? Changed { add { } remove { } }
        public void Add(HistoryEntry entry) => Added.Add(entry);
        public void Clear() => Added.Clear();
        public long TotalFreedBytes => Added.Sum(e => e.FreedBytes);
    }

    private sealed class FakeScan : IScanService
    {
        public static readonly CategoryInfo Temp = new() { Id = "temp-user", Name = "Temporary files", Description = "", Risk = RiskLevel.Safe };
        public static readonly CategoryInfo Old = new() { Id = "windows-old", Name = "Windows.old", Description = "", Risk = RiskLevel.Advanced, SelectedByDefault = false };

        public IReadOnlyCollection<string>? RequestedIds { get; private set; }
        public IReadOnlyList<CategoryInfo> Categories { get; } = new[] { Temp, Old };

        public Task<ScanResult> ScanAsync(ScanOptions options, IProgress<ScanProgress>? progress, CancellationToken ct)
        {
            RequestedIds = options.CategoryIds;
            var cat = new CategoryScanResult { Category = Temp };
            cat.Items.Add(new ScanItem { Path = @"C:\Temp\a.tmp", CategoryId = Temp.Id, Size = 4096 });
            return Task.FromResult(new ScanResult { Categories = new[] { cat }, Drives = options.Drives, Mode = options.Mode });
        }
    }

    private sealed class FakeCleaning : ICleaningService
    {
        public int Calls { get; private set; }
        public CleanOptions? Options { get; private set; }

        public Task<CleanResult> CleanAsync(IReadOnlyList<ScanItem> items, CleanOptions options, IProgress<CleanProgress>? progress, CancellationToken ct)
        {
            Calls++;
            Options = options;
            var outcomes = items.Select(i => new ItemOutcome(i, options.DryRun ? ItemStatus.Simulated : ItemStatus.Removed, i.Size)).ToList();
            return Task.FromResult(new CleanResult { Outcomes = outcomes, DryRun = options.DryRun });
        }
    }

    private sealed record Harness(CliApp App, StringWriter Out, StringWriter Err, FakeScan Scan, FakeCleaning Cleaning, FakeHistory History, FakeSettings Settings);

    private static Harness Create(bool interactive = true, params string[] input)
    {
        var scan = new FakeScan();
        var cleaning = new FakeCleaning();
        var history = new FakeHistory();
        var settings = new FakeSettings();
        var services = new ServiceCollection()
            .AddSingleton<IScanService>(scan)
            .AddSingleton<ICleaningService>(cleaning)
            .AddSingleton<IHistoryService>(history)
            .AddSingleton<ISettingsService>(settings)
            .AddSingleton<ILogService>(NullLogService.Instance)
            .AddSingleton<IProtectionService>(Protection.With(Protection.Name("node_modules")))
            .AddSingleton<IDuplicateFinderService>(new DuplicateFinderService(Protection.With(), NullLogService.Instance))
            .BuildServiceProvider();
        var lines = new Queue<string>(input);
        var output = new StringWriter();
        var error = new StringWriter();
        var console = new CliConsole { Out = output, Error = error, IsInteractive = interactive, ReadLine = () => lines.Count > 0 ? lines.Dequeue() : null };
        return new Harness(new CliApp(services, console), output, error, scan, cleaning, history, settings);
    }

    [Fact]
    public async Task Help_and_version()
    {
        var h = Create();
        Assert.Equal(CliApp.Usage, await h.App.RunAsync(Array.Empty<string>()));
        Assert.Contains("Commands:", h.Out.ToString());
        Assert.Equal(CliApp.Ok, await h.App.RunAsync(new[] { "scan", "--help" }));
        Assert.Contains("spaceguard scan", h.Out.ToString());
        Assert.Equal(CliApp.Ok, await h.App.RunAsync(new[] { "--version" }));
        Assert.Contains("a product by HelaO2", h.Out.ToString());
        Assert.Contains("support@helao2.com", h.Out.ToString());
    }

    [Theory]
    [InlineData("frobnicate")]
    [InlineData("scan", "--bogus")]
    [InlineData("large", "--min", "lots")]
    [InlineData("protect")]
    [InlineData("scan", "--report")]
    public async Task Usage_errors_return_2(params string[] args)
    {
        var h = Create();
        Assert.Equal(CliApp.Usage, await h.App.RunAsync(args));
        Assert.StartsWith("error:", h.Err.ToString());
    }

    [Fact]
    public async Task Unknown_option_without_value_is_reported_as_unknown()
    {
        var h = Create();
        Assert.Equal(CliApp.Usage, await h.App.RunAsync(new[] { "scan", "--bogus" }));
        Assert.Contains("doesn't accept --bogus", h.Err.ToString());
    }

    [Fact]
    public async Task Clean_refuses_without_yes_when_not_interactive()
    {
        var h = Create(interactive: false);
        Assert.Equal(CliApp.Usage, await h.App.RunAsync(new[] { "clean", "-d", "C:" }));
        Assert.Equal(0, h.Cleaning.Calls);
    }

    [Fact]
    public async Task Clean_does_nothing_when_the_user_declines()
    {
        var h = Create(true, "n");
        Assert.Equal(CliApp.Ok, await h.App.RunAsync(new[] { "clean", "-d", "C:" }));
        Assert.Equal(0, h.Cleaning.Calls);
        Assert.Contains("Nothing was changed", h.Out.ToString());
        Assert.Empty(h.History.Added);
    }

    [Fact]
    public async Task Clean_only_scans_safe_categories_and_cleans_after_yes()
    {
        var h = Create(true, "y");
        Assert.Equal(CliApp.Ok, await h.App.RunAsync(new[] { "clean", "-d", "C:" }));

        Assert.Equal(new[] { "temp-user" }, h.Scan.RequestedIds);
        Assert.Equal(1, h.Cleaning.Calls);
        Assert.False(h.Cleaning.Options!.DryRun);
        Assert.Single(h.History.Added);
        Assert.Contains("freed", h.Out.ToString());
    }

    [Fact]
    public async Task Clean_honours_dry_run_setting_and_flag()
    {
        var h = Create();
        h.Settings.Current.DryRunMode = true;
        Assert.Equal(CliApp.Ok, await h.App.RunAsync(new[] { "clean", "-d", "C:", "--yes" }));
        Assert.True(h.Cleaning.Options!.DryRun);

        var h2 = Create();
        Assert.Equal(CliApp.Ok, await h2.App.RunAsync(new[] { "clean", "-d", "C:", "-y", "--dry-run", "--json" }));
        Assert.True(h2.Cleaning.Options!.DryRun);
        Assert.Contains("\"dryRun\": true", h2.Out.ToString());
    }

    [Fact]
    public async Task Clean_with_password_lock_refuses_non_interactive()
    {
        var h = Create(interactive: false);
        h.Settings.Current.PasswordLockEnabled = true;
        Assert.Equal(CliApp.Failed, await h.App.RunAsync(new[] { "clean", "-d", "C:", "--yes" }));
        Assert.Equal(0, h.Cleaning.Calls);
    }

    [Fact]
    public async Task Protect_check_exit_code_reflects_protection()
    {
        using var tmp = new TempDir();
        var safe = tmp.Dir(@"project/node_modules");
        var plain = tmp.Dir("plain");

        var h = Create();
        Assert.Equal(CliApp.Ok, await h.App.RunAsync(new[] { "protect", "check", safe }));
        Assert.Contains("Protected", h.Out.ToString());
        Assert.Equal(CliApp.Failed, await h.App.RunAsync(new[] { "protect", "check", plain, "--json" }));
        Assert.Contains("\"isProtected\": false", h.Out.ToString());
    }

    [Fact]
    public async Task Duplicates_reports_groups_as_json()
    {
        using var tmp = new TempDir();
        tmp.File("a.bin", 20_000, fill: 4);
        tmp.File("b.bin", 20_000, fill: 4);

        var h = Create();
        Assert.Equal(CliApp.Ok, await h.App.RunAsync(new[] { "duplicates", "-p", tmp.Path, "--min", "1KB", "--json" }));
        Assert.Contains("\"groups\": 1", h.Out.ToString());
        Assert.Contains("\"wastedBytes\": 20000", h.Out.ToString());
    }

    [Fact]
    public void Table_aligns_columns()
    {
        var text = CliApp.Table(new[] { new[] { "a", "1" }, new[] { "bbb", "22" } }, false, true);
        Assert.Equal($"a     1{Environment.NewLine}bbb  22{Environment.NewLine}", text);
    }
}
