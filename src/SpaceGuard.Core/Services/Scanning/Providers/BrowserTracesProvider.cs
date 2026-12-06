using System.Diagnostics;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Scanning.Providers;

public enum BrowserTraceKind
{
    History,
    Cookies,
    Sessions,
}

/// <summary>Where a browser keeps its profiles, and how to tell it is running.</summary>
public sealed record BrowserLocation(string Name, string Root, bool IsFirefox, params string[] ProcessNames);

/// <summary>
/// Opt-in privacy cleanup: browsing history, cookies or saved sessions. Works from a short allow-list of
/// file names, so passwords, bookmarks, autofill, extensions and settings can never be selected.
/// Browsers that are running are skipped entirely so their databases are never left half-cleaned.
/// </summary>
public sealed class BrowserTracesProvider : IScanProvider
{
    /// <summary>Files that must never be removed by this provider, whatever the allow-lists say.</summary>
    internal static readonly HashSet<string> NeverTouch = new(StringComparer.OrdinalIgnoreCase)
    {
        "Login Data", "Login Data For Account", "Login Data-journal", "Bookmarks", "Bookmarks.bak", "Web Data", "Web Data-journal", "Preferences",
        "Secure Preferences", "Local State", "Extensions", "Local Extension Settings", "places.sqlite", "places.sqlite-wal", "logins.json", "key4.db",
        "formhistory.sqlite", "prefs.js", "favicons.sqlite", "cert9.db",
    };

    private static readonly string[] ChromiumHistory =
    {
        "History", "History-journal", "Visited Links", "Top Sites", "Top Sites-journal", "Shortcuts", "Shortcuts-journal",
        "Network Action Predictor", "Network Action Predictor-journal", "History Provider Cache",
    };
    private static readonly string[] ChromiumCookies = { @"Network\Cookies", @"Network\Cookies-journal", "Cookies", "Cookies-journal" };
    private static readonly string[] ChromiumSessionFiles = { "Current Session", "Current Tabs", "Last Session", "Last Tabs" };
    private static readonly string[] ChromiumSessionDirs = { "Sessions" };
    private static readonly string[] FirefoxCookies = { "cookies.sqlite", "cookies.sqlite-wal", "cookies.sqlite-shm" };
    private static readonly string[] FirefoxSessionFiles = { "sessionstore.jsonlz4" };
    private static readonly string[] FirefoxSessionDirs = { "sessionstore-backups" };

    private readonly IReadOnlyList<BrowserLocation> _browsers;
    private readonly Func<string, bool> _isRunning;

    internal BrowserTracesProvider(BrowserTraceKind kind, IReadOnlyList<BrowserLocation> browsers, Func<string, bool> isRunning)
    {
        Kind = kind;
        _browsers = browsers;
        _isRunning = isRunning;
        Info = Describe(kind);
    }

    public BrowserTraceKind Kind { get; }
    public CategoryInfo Info { get; }

    public static IEnumerable<IScanProvider> CreateAll()
    {
        var browsers = DefaultBrowsers();
        foreach (var kind in Enum.GetValues<BrowserTraceKind>())
            yield return new BrowserTracesProvider(kind, browsers, IsProcessRunning);
    }

    internal static IReadOnlyList<BrowserLocation> DefaultBrowsers() => new[]
    {
        new BrowserLocation("Edge", Path.Combine(KnownPaths.LocalAppData, "Microsoft", "Edge", "User Data"), false, "msedge"),
        new BrowserLocation("Chrome", Path.Combine(KnownPaths.LocalAppData, "Google", "Chrome", "User Data"), false, "chrome"),
        new BrowserLocation("Brave", Path.Combine(KnownPaths.LocalAppData, "BraveSoftware", "Brave-Browser", "User Data"), false, "brave"),
        new BrowserLocation("Vivaldi", Path.Combine(KnownPaths.LocalAppData, "Vivaldi", "User Data"), false, "vivaldi"),
        // Opera keeps profile data in Roaming ("Opera Stable", "Opera GX Stable").
        new BrowserLocation("Opera", Path.Combine(KnownPaths.RoamingAppData, "Opera Software"), false, "opera"),
        new BrowserLocation("Firefox", Path.Combine(KnownPaths.RoamingAppData, "Mozilla", "Firefox", "Profiles"), true, "firefox"),
    };

    private static bool IsProcessRunning(string name)
    {
        try
        {
            var processes = Process.GetProcessesByName(name);
            foreach (var p in processes) p.Dispose();
            return processes.Length > 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    internal static CategoryInfo Describe(BrowserTraceKind kind) => kind switch
    {
        BrowserTraceKind.History => new CategoryInfo
        {
            Id = "privacy-history",
            Name = "Browsing history",
            Description = "Visited pages, address-bar suggestions and top sites in Edge, Chrome, Brave, Vivaldi and Opera. Passwords, bookmarks and autofill are never touched. (Firefox keeps history together with bookmarks, so it's left alone.)",
            Warning = "Your browsing history and address-bar suggestions will be gone for good.",
            Icon = "History",
            Order = 240,
            Group = CategoryGroup.Privacy,
            Risk = RiskLevel.Review,
            SelectedByDefault = false,
            IncludedInQuickScan = false,
        },
        BrowserTraceKind.Cookies => new CategoryInfo
        {
            Id = "privacy-cookies",
            Name = "Cookies",
            Description = "Cookies that websites store to remember you, in every supported browser. Saved passwords stay, so signing back in is quick.",
            Warning = "You'll be signed out of most websites and they'll forget your preferences.",
            Icon = "Lock",
            Order = 241,
            Group = CategoryGroup.Privacy,
            Risk = RiskLevel.Review,
            SelectedByDefault = false,
            IncludedInQuickScan = false,
        },
        _ => new CategoryInfo
        {
            Id = "privacy-sessions",
            Name = "Saved tabs & sessions",
            Description = "The record of open and recently closed tabs that browsers use to restore your last session.",
            Warning = "Tabs your browser would reopen next time will be lost.",
            Icon = "Browser",
            Order = 242,
            Group = CategoryGroup.Privacy,
            Risk = RiskLevel.Review,
            SelectedByDefault = false,
            IncludedInQuickScan = false,
        },
    };

    public bool AppliesTo(ScanContext ctx) => _browsers.Any(b => ctx.IncludesPath(b.Root) && Directory.Exists(b.Root));

    public Task<CategoryScanResult> ScanAsync(ScanContext ctx, CancellationToken ct)
    {
        var result = new CategoryScanResult { Category = Info };
        var open = new List<string>();

        foreach (var browser in _browsers)
        {
            ct.ThrowIfCancellationRequested();
            if (!Directory.Exists(browser.Root) || !ctx.IncludesPath(browser.Root)) continue;
            var (files, dirs) = Targets(browser.IsFirefox);
            if (files.Length == 0 && dirs.Length == 0) continue;

            var profiles = Profiles(browser).ToList();
            if (profiles.Count == 0) continue;
            if (browser.ProcessNames.Any(_isRunning))
            {
                open.Add(browser.Name);
                continue;
            }

            foreach (var profile in profiles)
            {
                var label = $"{browser.Name} · {Path.GetFileName(profile)}";
                foreach (var relative in files)
                {
                    var path = Path.Combine(profile, relative.Replace('\\', Path.DirectorySeparatorChar));
                    if (!IsAllowed(path) || !File.Exists(path)) continue;
                    Add(ctx, result, path, label);
                }

                foreach (var dir in dirs)
                {
                    var root = Path.Combine(profile, dir);
                    if (!Directory.Exists(root)) continue;
                    foreach (var file in FastFileEnumerator.EnumerateFiles(root, true, ctx.Protection.ShouldRecurse, null, ct))
                        if (IsAllowed(file.Path)) Add(ctx, result, file.Path, label);
                    if (!result.PruneRoots.Contains(root, PathUtil.Comparer)) result.PruneRoots.Add(root);
                }
            }
        }

        var notes = new List<string>();
        if (open.Count > 0) notes.Add($"{string.Join(", ", open)} {(open.Count == 1 ? "is" : "are")} open, so {(open.Count == 1 ? "it was" : "they were")} skipped. Close {(open.Count == 1 ? "it" : "them")} and scan again.");
        if (Kind == BrowserTraceKind.History && _browsers.Any(b => b.IsFirefox && Directory.Exists(b.Root)))
            notes.Add("Firefox history is kept: it's stored together with your bookmarks.");
        if (notes.Count > 0) result.Note = string.Join(" ", notes);
        return Task.FromResult(result);
    }

    private (string[] Files, string[] Dirs) Targets(bool firefox) => (Kind, firefox) switch
    {
        (BrowserTraceKind.History, false) => (ChromiumHistory, Array.Empty<string>()),
        (BrowserTraceKind.History, true) => (Array.Empty<string>(), Array.Empty<string>()),
        (BrowserTraceKind.Cookies, false) => (ChromiumCookies, Array.Empty<string>()),
        (BrowserTraceKind.Cookies, true) => (FirefoxCookies, Array.Empty<string>()),
        (_, false) => (ChromiumSessionFiles, ChromiumSessionDirs),
        _ => (FirefoxSessionFiles, FirefoxSessionDirs),
    };

    /// <summary>Profile folders: Chromium ones hold a "Preferences" file, Firefox ones a "prefs.js".</summary>
    internal static IEnumerable<string> Profiles(BrowserLocation browser)
    {
        var marker = browser.IsFirefox ? "prefs.js" : "Preferences";
        IEnumerable<string> dirs;
        try
        {
            dirs = Directory.EnumerateDirectories(browser.Root).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }
        foreach (var dir in dirs)
            if (File.Exists(Path.Combine(dir, marker))) yield return dir;
    }

    internal static bool IsAllowed(string path) => !NeverTouch.Contains(Path.GetFileName(path));

    private static void Add(ScanContext ctx, CategoryScanResult result, string path, string label)
    {
        if (ctx.Protection.Check(path).IsProtected)
        {
            result.ProtectedSkipped++;
            return;
        }
        FileInfo info;
        try
        {
            info = new FileInfo(path);
            if (!info.Exists) return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            result.InaccessibleCount++;
            return;
        }
        result.Items.Add(new ScanItem
        {
            Path = path,
            CategoryId = result.Category.Id,
            Size = info.Length,
            LastModifiedUtc = info.LastWriteTimeUtc,
            Action = ItemActionKind.DeleteFile,
            DisplayName = $"{label} · {Path.GetFileName(path)}",
            Detail = path,
        });
        ctx.ReportFound(path, info.Length);
    }
}
