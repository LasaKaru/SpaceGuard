using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Scanning.Providers;

/// <summary>
/// Regenerable caches of popular desktop apps (mostly Electron/Chromium based). Only HTTP, code and
/// GPU caches are collected: settings, sign-ins, local storage, chats and offline downloads are never touched.
/// </summary>
public sealed class AppCacheProvider : LocationScanProvider
{
    /// <summary>Chromium/Electron cache folder names that are safe to empty.</summary>
    internal static readonly string[] ElectronCaches = { "Cache", "Code Cache", "GPUCache", "DawnCache", "DawnWebGPUCache", "DawnGraphiteCache", "ShaderCache", "GrShaderCache" };

    private readonly IReadOnlyList<string> _appRoots;
    private readonly IReadOnlyList<string> _extraFolders;

    internal AppCacheProvider(CategoryInfo info, IReadOnlyList<string> appRoots, IReadOnlyList<string>? extraFolders = null)
    {
        Info = info;
        _appRoots = appRoots;
        _extraFolders = extraFolders ?? Array.Empty<string>();
    }

    public override CategoryInfo Info { get; }

    internal IReadOnlyList<string> AppRoots => _appRoots;

    public static IEnumerable<IScanProvider> CreateAll()
    {
        var roaming = KnownPaths.RoamingAppData;
        var local = KnownPaths.LocalAppData;

        yield return App("app-teams", "Microsoft Teams cache", "Teams", 110,
            new[]
            {
                Path.Combine(roaming, "Microsoft", "Teams"),
                Path.Combine(local, "Packages", "MSTeams_8wekyb3d8bbwe", "LocalCache", "Microsoft", "MSTeams", "EBWebView"),
                Path.Combine(local, "Packages", "MSTeams_8wekyb3d8bbwe", "LocalCache", "Microsoft", "MSTeams", "EBWebView", "Default"),
            });
        yield return App("app-discord", "Discord cache", "Discord", 111,
            new[] { Path.Combine(roaming, "discord"), Path.Combine(roaming, "discordptb"), Path.Combine(roaming, "discordcanary") });
        yield return App("app-slack", "Slack cache", "Slack", 112,
            new[]
            {
                Path.Combine(roaming, "Slack"),
                Path.Combine(local, "Packages", "91750D7E.Slack_8she8kybcnzg4", "LocalCache", "Roaming", "Slack"),
            });
        yield return App("app-vscode", "Visual Studio Code cache", "VS Code", 113,
            new[] { Path.Combine(roaming, "Code"), Path.Combine(roaming, "Code - Insiders") },
            // Compiled-code cache and downloaded extension packages are rebuilt or re-downloaded on demand.
            extra: new[] { "CachedData", "CachedExtensionVSIXs" });
        yield return App("app-spotify", "Spotify web cache", "Spotify", 114,
            new[] { Path.Combine(local, "Spotify", "Browser") });
        yield return App("app-steam", "Steam web cache", "Steam", 115,
            new[] { Path.Combine(local, "Steam", "htmlcache") });
        yield return App("app-whatsapp", "WhatsApp cache", "WhatsApp", 116,
            new[] { Path.Combine(local, "Packages", "5319275A.WhatsAppDesktop_cv1g1gvanyjgm", "LocalCache", "EBWebView", "Default") });
    }

    private static AppCacheProvider App(string id, string name, string shortName, int order, string[] roots, string[]? extra = null) =>
        new(new CategoryInfo
        {
            Id = id,
            Name = name,
            Description = $"Web, code and GPU caches {shortName} rebuilds automatically. Sign-ins, settings, messages and downloads are not touched. Close {shortName} for the best result.",
            Group = CategoryGroup.Apps,
            Icon = "App",
            Order = order,
        }, roots, extra);

    public override bool AppliesTo(ScanContext ctx) => _appRoots.Any(r => ctx.IncludesPath(r) && Directory.Exists(r));

    protected override IEnumerable<ScanLocation> GetLocations(ScanContext ctx)
    {
        foreach (var root in _appRoots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (var cache in ElectronCaches.Concat(_extraFolders))
            {
                var dir = Path.Combine(root, cache);
                if (Directory.Exists(dir)) yield return new ScanLocation(dir, PruneEmptyFolders: true);
            }
        }
    }

    protected override void Finish(ScanContext ctx, CategoryScanResult result)
    {
        if (result.Items.Count > 0) result.Note = "Files the app is using right now are skipped automatically.";
    }
}
