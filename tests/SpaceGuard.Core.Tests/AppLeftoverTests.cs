using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Apps;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Protection;
using SpaceGuard.Core.Services.RegistryCleaning;
using SpaceGuard.Core.Utilities;
using SpaceGuard.ViewModels.Dialogs;
using SpaceGuard.ViewModels.Infrastructure;
using SpaceGuard.ViewModels.Pages;

namespace SpaceGuard.Core.Tests;

internal sealed class RecordingCleaning : ICleaningService
{
    public List<ScanItem> Items { get; } = new();
    public CleanOptions? Options { get; private set; }

    public Task<CleanResult> CleanAsync(IReadOnlyList<ScanItem> items, CleanOptions options, IProgress<CleanProgress>? progress, CancellationToken ct)
    {
        Items.AddRange(items);
        Options = options;
        var status = options.DryRun ? ItemStatus.Simulated : ItemStatus.Removed;
        if (!options.DryRun)
            foreach (var i in items)
                if (Directory.Exists(i.Path)) Directory.Delete(i.Path, true);
        return Task.FromResult(new CleanResult { Outcomes = items.Select(i => new ItemOutcome(i, status, i.Size)).ToList(), DryRun = options.DryRun });
    }
}

public class AppLeftoverTests
{
    private sealed class Env : IDisposable
    {
        public TempDir Tmp { get; } = new();
        public FakeRegistry Reg { get; } = new();
        public MemorySettings Settings { get; }
        public RecordingCleaning Cleaning { get; } = new();
        public LeftoverRoots Roots { get; }
        public AppLeftoverService Service { get; }

        public Env(IProtectionService? protection = null)
        {
            Settings = new MemorySettings(Tmp.Dir("data"));
            Roots = new LeftoverRoots(Tmp.Dir("pf"), Tmp.Dir("pf86"), Tmp.Dir("roaming"), Tmp.Dir("local"), Tmp.Dir("programdata"));
            var regCleaner = RegistryCleanerTests.Service(Reg, new FakeProbe(), Settings);
            Service = new AppLeftoverService(Reg, protection ?? Protection.With(), Cleaning, regCleaner, Settings, NullLogService.Instance, Roots,
                (_, _) => Task.CompletedTask);
        }

        public string Make(string root, string relative, int bytes = 100)
        {
            var path = Path.Combine(root, relative.Replace('\\', Path.DirectorySeparatorChar));
            Tmp.File(Path.GetRelativePath(Tmp.Path, Path.Combine(path, "file.dat")), bytes);
            return path;
        }

        public void Dispose() => Tmp.Dispose();
    }

    private static InstalledApp App(string name, string? publisher = null, string? location = null, string id = @"LocalMachine\Registry64\X") => new()
    {
        Id = id,
        Name = name,
        Publisher = publisher,
        InstallLocation = location,
    };

    [Theory]
    [InlineData("Foo Editor 2.4.1 (x64)", new[] { "Foo Editor 2.4.1 (x64)", "Foo Editor" })]
    [InlineData("Foo Editor", new[] { "Foo Editor" })]
    [InlineData("Bar v3.2", new[] { "Bar v3.2", "Bar" })]
    [InlineData("Microsoft", new string[0])]
    [InlineData("AB", new string[0])]
    [InlineData("Tool: Pro", new string[0])]
    public void Name_candidates(string name, string[] expected) => Assert.Equal(expected, AppLeftoverService.NameCandidates(name));

    [Fact]
    public void Publisher_candidates_drop_company_suffixes()
    {
        Assert.Equal(new[] { "Foo Software, Inc.", "Foo Software" }, AppLeftoverService.PublisherCandidates("Foo Software, Inc."));
        Assert.Empty(AppLeftoverService.PublisherCandidates("Microsoft Corporation"));
    }

    [Fact]
    public void Uninstall_key_is_derived_from_the_app_id()
    {
        Assert.Equal((RegHive.LocalMachine, RegistryScanner.Uninstall32 + @"\Foo"), AppLeftoverService.UninstallKeyOf(App("x", id: @"LocalMachine\Registry32\Foo")));
        Assert.Equal((RegHive.CurrentUser, RegistryScanner.Uninstall + @"\{GUID}"), AppLeftoverService.UninstallKeyOf(App("x", id: @"CurrentUser\Default\{GUID}")));
        Assert.Null(AppLeftoverService.UninstallKeyOf(App("x", id: "garbage")));
    }

    [Fact]
    public async Task Waits_until_the_uninstall_key_disappears()
    {
        using var env = new Env();
        var app = App("Foo", id: @"LocalMachine\Registry64\Foo");
        env.Reg.Value(RegHive.LocalMachine, RegistryScanner.Uninstall + @"\Foo", "DisplayName", "Foo");

        Assert.False(await env.Service.WaitForRemovalAsync(app, TimeSpan.FromSeconds(6)));
        env.Reg.DeleteKeyTree(RegHive.LocalMachine, RegistryScanner.Uninstall + @"\Foo");
        Assert.True(await env.Service.WaitForRemovalAsync(app, TimeSpan.FromSeconds(6)));
    }

    [Fact]
    public async Task Finds_exactly_named_folders_and_keys_only()
    {
        using var env = new Env();
        var install = env.Make(env.Roots.ProgramFiles!, @"Foo Editor");
        var roaming = env.Make(env.Roots.AppData!, @"Foo Software\Foo Editor", 300);
        var local = env.Make(env.Roots.LocalAppData!, @"Programs\Foo Editor");
        env.Make(env.Roots.AppData!, @"Foo Software\Other Tool");          // same vendor, different app
        env.Make(env.Roots.AppData!, @"Foo Editorial");                     // similar name only
        env.Make(env.Roots.ProgramData!, @"Foo");                           // too short / vendor
        env.Reg.Key(RegHive.CurrentUser, @"SOFTWARE\Foo Software\Foo Editor")
               .Key(RegHive.CurrentUser, @"SOFTWARE\Foo Software\Other Tool")
               .Key(RegHive.LocalMachine, @"SOFTWARE\WOW6432Node\Foo Editor")
               .Key(RegHive.LocalMachine, @"SOFTWARE\Microsoft\Foo Editor");

        var app = App("Foo Editor 2.1", "Foo Software, Inc.", install);
        var scan = await env.Service.FindAsync(app, new[] { App("Other Tool", "Foo Software, Inc.", id: "LocalMachine\\Registry64\\Y") });

        Assert.Equal(new[] { install, roaming, local }.OrderBy(p => p), scan.Folders.Select(f => f.Path).OrderBy(p => p));
        Assert.Equal(500, scan.TotalBytes);
        Assert.Equal(new[] { @"HKEY_CURRENT_USER\SOFTWARE\Foo Software\Foo Editor", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Foo Editor" },
            scan.RegistryKeys.Select(k => k.FullKey).OrderBy(k => k));
        Assert.All(scan.RegistryKeys, k => Assert.Equal(RegistryIssueKind.AppLeftover, k.Kind));
    }

    [Fact]
    public async Task Never_suggests_folders_shared_with_installed_apps_or_protected()
    {
        using var env = new Env(Protection.With(Protection.Name("Keep Me")));
        env.Make(env.Roots.ProgramFiles!, "Python");
        env.Make(env.Roots.AppData!, "Keep Me");
        env.Make(env.Roots.LocalAppData!, @"Suite\Part");

        // Another Python version is still installed: "Python" is shared.
        var python = await env.Service.FindAsync(App("Python 3.11"), new[] { App("Python 3.12", id: "LocalMachine\\Registry64\\P12") });
        Assert.Empty(python.Folders);

        var protectedScan = await env.Service.FindAsync(App("Keep Me"), Array.Empty<InstalledApp>());
        Assert.Empty(protectedScan.Folders);

        // Its install folder contains another installed app.
        var suite = Path.Combine(env.Roots.LocalAppData!, "Suite");
        var other = App("Part", location: Path.Combine(suite, "Part"), id: "LocalMachine\\Registry64\\Part");
        var suiteScan = await env.Service.FindAsync(App("Suite", location: suite), new[] { other });
        Assert.Empty(suiteScan.Folders);

        // An install location outside the usual roots is ignored.
        var outside = env.Tmp.Dir("elsewhere");
        var outsideScan = await env.Service.FindAsync(App("Elsewhere App", location: outside), Array.Empty<InstalledApp>());
        Assert.Empty(outsideScan.Folders);
    }

    [Fact]
    public async Task Remove_uses_recycle_bin_backs_up_keys_and_tidies_empty_vendor_folder()
    {
        using var env = new Env();
        var roaming = env.Make(env.Roots.AppData!, @"Foo Software\Foo Editor");
        env.Reg.Value(RegHive.CurrentUser, @"SOFTWARE\Foo Editor", "Theme", "dark");
        var app = App("Foo Editor", "Foo Software");
        var scan = await env.Service.FindAsync(app, Array.Empty<InstalledApp>());

        var result = await env.Service.RemoveAsync(app, scan.Folders, scan.RegistryKeys);

        Assert.Equal(DeleteMode.RecycleBin, env.Cleaning.Options!.Mode);
        Assert.Equal(roaming, Assert.Single(env.Cleaning.Items).Path);
        Assert.False(Directory.Exists(Path.Combine(env.Roots.AppData!, "Foo Software")));
        Assert.True(Directory.Exists(env.Roots.AppData!));
        Assert.Equal(1, result.RemovedKeys);
        Assert.NotNull(result.Registry!.BackupPath);
        Assert.False(env.Reg.KeyExists(RegHive.CurrentUser, @"SOFTWARE\Foo Editor"));
    }

    [Fact]
    public async Task Uninstall_flow_offers_leftovers_and_cleans_selected()
    {
        using var env = new Env();
        var folder = env.Make(env.Roots.AppData!, "Foo Editor", 400);
        env.Make(env.Roots.LocalAppData!, "Foo Editor", 50);
        var model = App("Foo Editor", id: @"LocalMachine\Registry64\Foo");
        var dialogs = new FakeDialogs
        {
            // Untick the second folder.
            OnDialog = d => ((LeftoversDialogViewModel)d).Entries.Single(e => !e.Title.StartsWith(folder)).IsSelected = false,
        };
        var toasts = new FakeToasts();
        var history = new Services.Settings.JsonHistoryService(NullLogService.Instance, env.Settings);
        var vm = new AppsViewModel(new StubApps(), new FakeActions(), dialogs, new NullClipboard(), toasts,
            new CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger(), NullLogService.Instance, env.Service, new AllowGuard(), history, env.Settings);

        await vm.FollowUninstallAsync(new InstalledAppViewModel(model));

        var dialog = Assert.IsType<LeftoversDialogViewModel>(Assert.Single(dialogs.Dialogs));
        Assert.Equal(400, dialog.SelectedBytes);
        Assert.Equal(folder, Assert.Single(env.Cleaning.Items).Path);
        Assert.Contains(toasts.Shown, t => t.Message.Contains("moved to the Recycle Bin"));
        Assert.Equal("App leftovers", Assert.Single(history.Entries).Kind);
    }

    [Fact]
    public void Summary_text()
    {
        var files = new CleanResult { Outcomes = new[] { new ItemOutcome(new ScanItem { Path = "a", CategoryId = "c" }, ItemStatus.Removed, 2048) } };
        var reg = new RegistryFixResult(2, 0, 0, "b.reg", false, Array.Empty<string>());
        Assert.Equal("Foo: 1 folder (2 KB) moved to the Recycle Bin, 2 registry keys removed (backup saved).",
            AppsViewModel.Summarize("Foo", new LeftoverCleanResult(files, reg)));
    }

    private sealed class StubApps : IInstalledAppsService
    {
        public Task<IReadOnlyList<InstalledApp>> GetAppsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<InstalledApp>>(Array.Empty<InstalledApp>());
        public Task<long> MeasureAsync(InstalledApp app, CancellationToken ct = default) => Task.FromResult(0L);
        public bool LaunchUninstaller(InstalledApp app, out string? error)
        {
            error = null;
            return true;
        }
    }

    private sealed class NullClipboard : ViewModels.Abstractions.IClipboardService
    {
        public void SetText(string text) { }
    }
}
