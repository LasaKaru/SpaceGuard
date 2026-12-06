using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Scanning;
using SpaceGuard.Core.Services.Scanning.Providers;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Tests;

public class BrowserTracesTests
{
    private static (TempDir Tmp, BrowserLocation[] Browsers) Sample()
    {
        var tmp = new TempDir();
        // Chrome with two profiles and a non-profile folder.
        foreach (var profile in new[] { "Default", "Profile 1" })
        {
            var p = $@"chrome\{profile}";
            tmp.File($@"{p}\Preferences", 10);
            tmp.File($@"{p}\History", 1000);
            tmp.File($@"{p}\History-journal", 10);
            tmp.File($@"{p}\Visited Links", 50);
            tmp.File($@"{p}\Network\Cookies", 300);
            tmp.File($@"{p}\Sessions\Session_1", 70);
            tmp.File($@"{p}\Current Tabs", 5);
            // Never touched:
            tmp.File($@"{p}\Login Data", 400);
            tmp.File($@"{p}\Bookmarks", 400);
            tmp.File($@"{p}\Web Data", 400);
            tmp.File($@"{p}\Cache\data_0", 400);
        }
        tmp.File(@"chrome\ShaderCache\x", 10);

        var ff = @"firefox\abc.default-release";
        tmp.File($@"{ff}\prefs.js", 10);
        tmp.File($@"{ff}\places.sqlite", 2000);
        tmp.File($@"{ff}\cookies.sqlite", 600);
        tmp.File($@"{ff}\logins.json", 100);
        tmp.File($@"{ff}\sessionstore.jsonlz4", 80);
        tmp.File($@"{ff}\sessionstore-backups\recovery.jsonlz4", 90);

        var browsers = new[]
        {
            new BrowserLocation("Chrome", Path.Combine(tmp.Path, "chrome"), false, "chrome"),
            new BrowserLocation("Firefox", Path.Combine(tmp.Path, "firefox"), true, "firefox"),
        };
        return (tmp, browsers);
    }

    private static ScanContext Context(string anyPath) =>
        new(new[] { PathUtil.GetRoot(PathUtil.Normalize(anyPath)) }, Protection.With(), new AppSettings(), null, 1);

    private static async Task<CategoryScanResult> Scan(BrowserTraceKind kind, BrowserLocation[] browsers, string root, params string[] running)
    {
        var provider = new BrowserTracesProvider(kind, browsers, name => running.Contains(name));
        var ctx = Context(root);
        Assert.True(provider.AppliesTo(ctx));
        return await provider.ScanAsync(ctx, CancellationToken.None);
    }

    private static string[] Names(CategoryScanResult r) => r.Items.Select(i => Path.GetFileName(i.Path)).Distinct().OrderBy(n => n).ToArray();

    [Fact]
    public async Task History_covers_chromium_only_and_keeps_firefox_places()
    {
        var (tmp, browsers) = Sample();
        using (tmp)
        {
            var r = await Scan(BrowserTraceKind.History, browsers, tmp.Path);
            Assert.Equal(new[] { "History", "History-journal", "Visited Links" }, Names(r));
            Assert.Equal(6, r.Items.Count);
            Assert.Contains("Firefox history is kept", r.Note);
            Assert.Contains(r.Items, i => i.Name == "Chrome · Profile 1 · History");
        }
    }

    [Fact]
    public async Task Cookies_from_every_browser()
    {
        var (tmp, browsers) = Sample();
        using (tmp)
        {
            var r = await Scan(BrowserTraceKind.Cookies, browsers, tmp.Path);
            Assert.Equal(new[] { "Cookies", "cookies.sqlite" }, Names(r));
            Assert.Equal(3, r.Items.Count);
            Assert.Equal(1200, r.TotalBytes);
        }
    }

    [Fact]
    public async Task Sessions_include_session_folders()
    {
        var (tmp, browsers) = Sample();
        using (tmp)
        {
            var r = await Scan(BrowserTraceKind.Sessions, browsers, tmp.Path);
            Assert.Equal(new[] { "Current Tabs", "recovery.jsonlz4", "Session_1", "sessionstore.jsonlz4" }, Names(r));
            Assert.Contains(r.PruneRoots, p => p.EndsWith("Sessions"));
        }
    }

    [Fact]
    public async Task Running_browsers_are_skipped_entirely()
    {
        var (tmp, browsers) = Sample();
        using (tmp)
        {
            var r = await Scan(BrowserTraceKind.Cookies, browsers, tmp.Path, "chrome");
            Assert.Equal(new[] { "cookies.sqlite" }, Names(r));
            Assert.Contains("Chrome is open", r.Note);
        }
    }

    [Fact]
    public async Task Passwords_bookmarks_and_autofill_are_never_listed()
    {
        var (tmp, browsers) = Sample();
        using (tmp)
        {
            foreach (var kind in Enum.GetValues<BrowserTraceKind>())
            {
                var r = await Scan(kind, browsers, tmp.Path);
                Assert.DoesNotContain(r.Items, i => BrowserTracesProvider.NeverTouch.Contains(Path.GetFileName(i.Path)));
                Assert.DoesNotContain(r.Items, i => i.Path.Contains("Cache"));
            }
        }
    }

    [Fact]
    public void Categories_are_opt_in_privacy_items()
    {
        foreach (var kind in Enum.GetValues<BrowserTraceKind>())
        {
            var info = BrowserTracesProvider.Describe(kind);
            Assert.Equal(CategoryGroup.Privacy, info.Group);
            Assert.Equal(RiskLevel.Review, info.Risk);
            Assert.False(info.SelectedByDefault);
            Assert.False(info.IncludedInQuickScan);
            Assert.False(string.IsNullOrEmpty(info.Warning));
        }
        Assert.Equal(3, ProviderCatalog.CreateAll().Count(p => p.Info.Group == CategoryGroup.Privacy));
        Assert.Equal(ProviderCatalog.CreateAll().Count(), ProviderCatalog.CreateAll().Select(p => p.Info.Id).Distinct().Count());
    }
}
