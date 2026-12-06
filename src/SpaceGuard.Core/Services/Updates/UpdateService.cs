using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Settings;

namespace SpaceGuard.Core.Services.Updates;

/// <summary>A published release on GitHub.</summary>
public sealed record ReleaseInfo(
    string Version,
    string Title,
    string? Notes,
    string PageUrl,
    DateTime? Published,
    string? DownloadUrl,
    string? DownloadName,
    long DownloadBytes);

public enum UpdateStatus
{
    UpToDate,
    UpdateAvailable,
    /// <summary>The repository has no published release yet (or isn't public).</summary>
    NoReleases,
    Failed,
}

public sealed record UpdateCheckResult(UpdateStatus Status, string CurrentVersion, ReleaseInfo? Latest, string? Error = null)
{
    public bool IsUpdateAvailable => Status == UpdateStatus.UpdateAvailable;
}

public interface IUpdateService
{
    string CurrentVersion { get; }

    /// <summary>Asks GitHub for the latest release. Never throws; failures come back as <see cref="UpdateStatus.Failed"/>.</summary>
    Task<UpdateCheckResult> CheckAsync(CancellationToken ct = default);

    /// <summary>Automatic checks are on and the last one was more than a day ago.</summary>
    bool IsAutoCheckDue { get; }

    /// <summary>Don't remind about this version again (a newer one still will).</summary>
    void Skip(string version);

    bool IsSkipped(string version);
}

public sealed class UpdateService : IUpdateService
{
    public static readonly TimeSpan AutoCheckInterval = TimeSpan.FromDays(1);

    private static readonly string[] InstallerExtensions = { ".msi", ".exe", ".msix", ".zip" };

    private readonly HttpClient _http;
    private readonly ISettingsService _settings;
    private readonly ILogService _log;
    private readonly Func<DateTime> _clock;

    public UpdateService(ISettingsService settings, ILogService log)
        : this(new HttpClientHandler(), settings, log, ReadVersion(), () => DateTime.Now)
    {
    }

    internal UpdateService(HttpMessageHandler handler, ISettingsService settings, ILogService log, string currentVersion, Func<DateTime> clock)
    {
        _settings = settings;
        _log = log;
        _clock = clock;
        CurrentVersion = currentVersion;
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        // GitHub requires a User-Agent; keep it generic.
        try
        {
            _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(Brand.Product, currentVersion));
        }
        catch (FormatException)
        {
            _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(Brand.Product, "1.0"));
        }
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    public string CurrentVersion { get; }

    private static string ReadVersion()
    {
        var info = typeof(UpdateService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return string.IsNullOrWhiteSpace(info) ? "1.0.0" : info.Split('+')[0];
    }

    public bool IsAutoCheckDue
    {
        get
        {
            var u = _settings.Current.Updates;
            return u.AutoCheck && (u.LastCheck is not { } last || _clock() - last >= AutoCheckInterval || last > _clock());
        }
    }

    public void Skip(string version) => _settings.Update(s => s.Updates.SkippedVersion = version);

    public bool IsSkipped(string version) =>
        _settings.Current.Updates.SkippedVersion is { } skipped && SemVersion.Compare(version, skipped) <= 0;

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken ct = default)
    {
        UpdateCheckResult result;
        try
        {
            using var response = await _http.GetAsync(Brand.LatestReleaseApi, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                result = new UpdateCheckResult(UpdateStatus.NoReleases, CurrentVersion, null);
            }
            else if (!response.IsSuccessStatusCode)
            {
                var reason = response.StatusCode is HttpStatusCode.Forbidden or (HttpStatusCode)429
                    ? "GitHub is limiting requests right now. Try again in a little while."
                    : $"GitHub answered {(int)response.StatusCode} {response.ReasonPhrase}.";
                result = new UpdateCheckResult(UpdateStatus.Failed, CurrentVersion, null, reason);
            }
            else
            {
                var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                var latest = Parse(json);
                if (latest is null)
                    result = new UpdateCheckResult(UpdateStatus.NoReleases, CurrentVersion, null);
                else
                    result = new UpdateCheckResult(SemVersion.Compare(latest.Version, CurrentVersion) > 0 ? UpdateStatus.UpdateAvailable : UpdateStatus.UpToDate,
                        CurrentVersion, latest);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            _log.Warn($"Update check failed: {ex.Message}");
            result = new UpdateCheckResult(UpdateStatus.Failed, CurrentVersion, null,
                ex is TaskCanceledException ? "GitHub didn't answer in time." : "Couldn't reach GitHub. Check your internet connection.");
        }

        if (result.Status != UpdateStatus.Failed) _settings.Update(s => s.Updates.LastCheck = _clock());
        _log.Info($"Update check: {result.Status} (current {CurrentVersion}, latest {result.Latest?.Version ?? "none"}).");
        return result;
    }

    /// <summary>Reads GitHub's "latest release" JSON. Drafts and pre-releases are ignored.</summary>
    internal static ReleaseInfo? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (Bool(root, "draft") || Bool(root, "prerelease")) return null;

        var tag = Str(root, "tag_name");
        if (string.IsNullOrWhiteSpace(tag) || !SemVersion.TryParse(tag, out _)) return null;
        var version = SemVersion.Normalize(tag);

        string? downloadUrl = null, downloadName = null;
        long downloadBytes = 0;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            var candidates = assets.EnumerateArray()
                .Select(a => (Name: Str(a, "name") ?? string.Empty, Url: Str(a, "browser_download_url"), Size: a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0))
                .Where(a => a.Url is not null && a.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                .Select(a => (a.Name, a.Url, a.Size, Rank: Array.FindIndex(InstallerExtensions, e => a.Name.EndsWith(e, StringComparison.OrdinalIgnoreCase))))
                .Where(a => a.Rank >= 0)
                .Where(a => !IsSideAsset(a.Name))
                .OrderBy(a => a.Rank)
                .ThenByDescending(a => a.Name.Contains("x64", StringComparison.OrdinalIgnoreCase) || a.Name.Contains("setup", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (candidates.Count > 0)
            {
                downloadName = candidates[0].Name;
                downloadUrl = candidates[0].Url;
                downloadBytes = candidates[0].Size;
            }
        }

        var page = Str(root, "html_url");
        if (page is null || !page.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) page = Brand.ReleasesPage;
        DateTime? published = root.TryGetProperty("published_at", out var p) && p.ValueKind == JsonValueKind.String && p.TryGetDateTime(out var d) ? d.ToLocalTime() : null;
        var title = Str(root, "name");

        return new ReleaseInfo(version, string.IsNullOrWhiteSpace(title) ? $"{Brand.Product} {version}" : title.Trim(), Str(root, "body")?.Trim(),
            page, published, downloadUrl, downloadName, downloadBytes);
    }

    /// <summary>Command-line tool, symbols, source and winget-manifest archives are not the app download.</summary>
    private static bool IsSideAsset(string name) =>
        new[] { "cli", "symbols", "pdb", "source", "src", "winget", "manifests" }.Any(w =>
            System.Text.RegularExpressions.Regex.IsMatch(name, $@"(^|[-_. ]){w}([-_. ]|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase));

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}

/// <summary>Minimal semantic-version comparison for tags like "v1.2.0" or "1.3.0-beta.2".</summary>
public static class SemVersion
{
    public static string Normalize(string tag)
    {
        var t = tag.Trim();
        if (t.StartsWith("v", StringComparison.OrdinalIgnoreCase)) t = t[1..];
        return t.Split('+')[0];
    }

    public static bool TryParse(string text, out (int[] Numbers, string? Pre) version)
    {
        version = (Array.Empty<int>(), null);
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = Normalize(text);
        var dash = t.IndexOf('-');
        var core = dash >= 0 ? t[..dash] : t;
        var pre = dash >= 0 ? t[(dash + 1)..] : null;
        var parts = core.Split('.');
        if (parts.Length is < 1 or > 4) return false;
        var numbers = new int[4];
        for (var i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out numbers[i]))
                return false;
        version = (numbers, string.IsNullOrEmpty(pre) ? null : pre);
        return true;
    }

    /// <summary>Negative when a &lt; b. Unparseable versions sort lowest.</summary>
    public static int Compare(string a, string b)
    {
        var okA = TryParse(a, out var va);
        var okB = TryParse(b, out var vb);
        if (!okA || !okB) return okA.CompareTo(okB);
        for (var i = 0; i < 4; i++)
        {
            var c = va.Numbers[i].CompareTo(vb.Numbers[i]);
            if (c != 0) return c;
        }
        if (va.Pre is null && vb.Pre is null) return 0;
        if (va.Pre is null) return 1;   // 1.0.0 > 1.0.0-beta
        if (vb.Pre is null) return -1;
        return ComparePre(va.Pre, vb.Pre);
    }

    private static int ComparePre(string a, string b)
    {
        var pa = a.Split('.');
        var pb = b.Split('.');
        for (var i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            if (i >= pa.Length) return -1;
            if (i >= pb.Length) return 1;
            var na = int.TryParse(pa[i], out var ia);
            var nb = int.TryParse(pb[i], out var ib);
            var c = na && nb ? ia.CompareTo(ib) : na ? -1 : nb ? 1 : string.CompareOrdinal(pa[i], pb[i]);
            if (c != 0) return c;
        }
        return 0;
    }
}
