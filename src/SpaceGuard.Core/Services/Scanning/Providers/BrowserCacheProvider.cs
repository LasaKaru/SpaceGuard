using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Scanning.Providers;

/// <summary>
/// Cache-only cleanup for a browser. Never touches cookies, history, passwords, extensions or
/// site storage — only the HTTP/code/GPU caches the browser regenerates.
/// </summary>
public sealed class BrowserCacheProvider : LocationScanProvider
{
    private static readonly string[] ChromiumProfileCaches = { "Cache", "Code Cache", "GPUCache", "DawnCache", "DawnWebGPUCache", "DawnGraphiteCache" };
    private static readonly string[] ChromiumRootCaches = { "ShaderCache", "GrShaderCache", "GraphiteDawnCache" };
    private static readonly string[] FirefoxCaches = { "cache2", "startupCache", "thumbnails", "jumpListCache" };

    private readonly string _userDataRoot;
    private readonly bool _isFirefox;

    private BrowserCacheProvider(CategoryInfo info, string userDataRoot, bool isFirefox)
    {
        Info = info;
        _userDataRoot = userDataRoot;
        _isFirefox = isFirefox;
    }

    public override CategoryInfo Info { get; }

    public static IEnumerable<IScanProvider> CreateAll()
    {
        yield return Chromium("browser-edge", "Microsoft Edge cache", "Edge", 100, KnownPaths.LocalAppData, "Microsoft", "Edge", "User Data");
        yield return Chromium("browser-chrome", "Google Chrome cache", "Chrome", 101, KnownPaths.LocalAppData, "Google", "Chrome", "User Data");
        yield return Chromium("browser-brave", "Brave cache", "Brave", 102, KnownPaths.LocalAppData, "BraveSoftware", "Brave-Browser", "User Data");
        yield return Chromium("browser-vivaldi", "Vivaldi cache", "Vivaldi", 104, KnownPaths.LocalAppData, "Vivaldi", "User Data");
        // Opera keeps each channel ("Opera Stable", "Opera GX Stable") as a profile-like folder.
        yield return Chromium("browser-opera", "Opera cache", "Opera", 105, KnownPaths.LocalAppData, "Opera Software");
        yield return new BrowserCacheProvider(new CategoryInfo
        {
            Id = "browser-firefox",
            Name = "Mozilla Firefox cache",
            Description = "Cached web content. Your history, logins, cookies and bookmarks are not touched. Close Firefox for the best result.",
            Group = CategoryGroup.Browsers,
            Icon = "Browser",
            Order = 103,
        }, Path.Combine(KnownPaths.LocalAppData, "Mozilla", "Firefox", "Profiles"), isFirefox: true);
    }

    private static BrowserCacheProvider Chromium(string id, string name, string shortName, int order, params string[] root) =>
        new(new CategoryInfo
        {
            Id = id,
            Name = name,
            Description = $"Cached web content and compiled scripts. Your history, passwords, cookies and extensions are not touched. Close {shortName} for the best result.",
            Group = CategoryGroup.Browsers,
            Icon = "Browser",
            Order = order,
        }, Path.Combine(root), isFirefox: false);

    public override bool AppliesTo(ScanContext ctx) => ctx.IncludesPath(_userDataRoot) && Directory.Exists(_userDataRoot);

    protected override IEnumerable<ScanLocation> GetLocations(ScanContext ctx)
    {
        if (!Directory.Exists(_userDataRoot)) yield break;

        if (_isFirefox)
        {
            foreach (var profile in FastFileEnumerator.EnumerateDirectories(_userDataRoot))
                foreach (var cache in FirefoxCaches)
                    yield return new ScanLocation(Path.Combine(profile.Path, cache), PruneEmptyFolders: true);
            yield break;
        }

        foreach (var cache in ChromiumRootCaches)
            yield return new ScanLocation(Path.Combine(_userDataRoot, cache), PruneEmptyFolders: true);

        foreach (var profile in FastFileEnumerator.EnumerateDirectories(_userDataRoot))
        {
            foreach (var cache in ChromiumProfileCaches)
            {
                var dir = Path.Combine(profile.Path, cache);
                if (Directory.Exists(dir)) yield return new ScanLocation(dir, PruneEmptyFolders: true);
            }
        }
    }

    protected override void Finish(ScanContext ctx, CategoryScanResult result)
    {
        if (result.Items.Count > 0) result.Note = "Files the browser is using right now are skipped automatically.";
    }
}
