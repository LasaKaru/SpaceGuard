using System.IO.Enumeration;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Protection;

public sealed record ProtectionMatch(bool IsProtected, string? Reason = null, bool IsSystemCritical = false)
{
    public static readonly ProtectionMatch NotProtected = new(false);
}

public interface IProtectionService
{
    /// <summary>Full check: system-critical locations, the Never-Clean list and all enabled user rules.</summary>
    ProtectionMatch Check(string path, bool isDirectory = false);

    /// <summary>Only the non-negotiable checks (system-critical + Never-Clean list).</summary>
    ProtectionMatch CheckCritical(string path, bool isDirectory = false);

    /// <summary>Used by enumerators to prune whole protected trees.</summary>
    bool ShouldRecurse(string directory);

    int ActiveRuleCount { get; }
    void Reload();
}

/// <summary>
/// The safety core of SpaceGuard. Every deletion is re-validated here right before it happens,
/// regardless of what the scanner reported.
/// </summary>
public sealed class ProtectionService : IProtectionService
{
    private readonly ISettingsService? _settings;
    private volatile Snapshot _snapshot;

    public ProtectionService(ISettingsService settings)
    {
        _settings = settings;
        _snapshot = Build(settings.Current.ProtectedRules, settings.Current.NeverClean, SystemCriticalPaths());
        settings.Changed += (_, _) => Reload();
    }

    /// <summary>For tests and tools: explicit rules and critical locations.</summary>
    internal ProtectionService(IEnumerable<ProtectedRule> rules, IEnumerable<string> neverClean, CriticalPaths? critical = null)
    {
        _snapshot = Build(rules, neverClean, critical ?? CriticalPaths.Empty);
    }

    public int ActiveRuleCount => _snapshot.ActiveRuleCount;

    public void Reload()
    {
        if (_settings is null) return;
        _snapshot = Build(_settings.Current.ProtectedRules, _settings.Current.NeverClean, SystemCriticalPaths());
    }

    public bool ShouldRecurse(string directory) => !Check(directory, isDirectory: true).IsProtected;

    public ProtectionMatch CheckCritical(string path, bool isDirectory = false)
    {
        var s = _snapshot;
        var normalized = PathUtil.Normalize(path);
        if (normalized.Length == 0) return new ProtectionMatch(true, "Empty path", true);
        return CheckCriticalCore(s, normalized) ?? CheckNeverClean(s, normalized) ?? ProtectionMatch.NotProtected;
    }

    public ProtectionMatch Check(string path, bool isDirectory = false)
    {
        var s = _snapshot;
        var normalized = PathUtil.Normalize(path);
        if (normalized.Length == 0) return new ProtectionMatch(true, "Empty path", true);

        var critical = CheckCriticalCore(s, normalized) ?? CheckNeverClean(s, normalized);
        if (critical is not null) return critical;

        foreach (var (root, rule) in s.FolderRules)
        {
            if (PathUtil.IsSameOrUnder(normalized, root))
                return new ProtectionMatch(true, $"Protected folder: {rule.Description ?? rule.Value}");
        }

        if (s.NameRules.Count > 0)
        {
            var segments = PathUtil.Segments(normalized);
            var count = isDirectory ? segments.Length : segments.Length - 1;
            for (var i = 0; i < count; i++)
            {
                foreach (var rule in s.NameRules)
                {
                    if (Matches(rule.Value, segments[i]))
                        return new ProtectionMatch(true, $"Protected folder name \"{rule.Value}\" ({rule.Description ?? "custom rule"})");
                }
            }
        }

        if (!isDirectory && s.PatternRules.Count > 0)
        {
            var name = PathUtil.GetFileName(normalized);
            foreach (var rule in s.PatternRules)
            {
                if (Matches(rule.Value, name))
                    return new ProtectionMatch(true, $"Protected file type \"{rule.Value}\" ({rule.Description ?? "custom rule"})");
            }
        }

        return ProtectionMatch.NotProtected;
    }

    private static ProtectionMatch? CheckCriticalCore(Snapshot s, string normalized)
    {
        if (PathUtil.IsDriveRoot(normalized)) return new ProtectionMatch(true, "Drive root", true);

        foreach (var exact in s.CriticalExact)
        {
            if (normalized.Equals(exact, PathUtil.Comparison))
                return new ProtectionMatch(true, "System location (contents may be cleaned, the folder itself is kept)", true);
        }

        foreach (var root in s.CriticalTrees)
        {
            if (PathUtil.IsSameOrUnder(normalized, root))
                return new ProtectionMatch(true, "System-critical location", true);
        }

        var name = PathUtil.GetFileName(normalized);
        foreach (var pattern in s.CriticalFilePatterns)
        {
            if (Matches(pattern, name))
                return new ProtectionMatch(true, "System file", true);
        }

        return null;
    }

    private static ProtectionMatch? CheckNeverClean(Snapshot s, string normalized)
    {
        foreach (var never in s.NeverClean)
        {
            if (PathUtil.IsSameOrUnder(normalized, never))
                return new ProtectionMatch(true, "In your Never-Clean list");
        }
        return null;
    }

    private static bool Matches(string pattern, string value) =>
        pattern.AsSpan().IndexOfAny('*', '?') >= 0
            ? FileSystemName.MatchesSimpleExpression(pattern, value, ignoreCase: true)
            : string.Equals(pattern, value, PathUtil.Comparison);

    private static Snapshot Build(IEnumerable<ProtectedRule> rules, IEnumerable<string> neverClean, CriticalPaths critical)
    {
        var enabled = rules.Where(r => r.IsEnabled && !string.IsNullOrWhiteSpace(r.Value)).ToList();
        var folderRules = enabled.Where(r => r.Type == ProtectionRuleType.Folder)
            .Select(r => (Root: PathUtil.Normalize(r.Value), Rule: r))
            .Where(t => t.Root.Length > 0)
            .ToList();

        return new Snapshot(
            folderRules,
            enabled.Where(r => r.Type == ProtectionRuleType.FolderName).ToList(),
            enabled.Where(r => r.Type == ProtectionRuleType.FilePattern).ToList(),
            neverClean.Select(PathUtil.Normalize).Where(p => p.Length > 0).ToList(),
            critical.Trees.Select(PathUtil.Normalize).Where(p => p.Length > 0).Distinct(PathUtil.Comparer).ToList(),
            critical.Exact.Select(PathUtil.Normalize).Where(p => p.Length > 0).Distinct(PathUtil.Comparer).ToList(),
            critical.FilePatterns.ToList(),
            enabled.Count);
    }

    /// <summary>Locations that can never be deleted, whatever the user configures.</summary>
    public static CriticalPaths SystemCriticalPaths()
    {
        var win = KnownPaths.Windows;
        var sysRoot = KnownPaths.SystemDriveRoot;
        var trees = new List<string>();
        var exact = new List<string>();

        if (!string.IsNullOrEmpty(win))
        {
            foreach (var sub in new[] { "System32", "SysWOW64", "WinSxS", "servicing", "assembly", "Microsoft.NET", "Boot", "Fonts", "INF", "Installer", "SystemApps", "SystemResources", "ImmersiveControlPanel", "PolicyDefinitions", "Registration", "security", "Resources" })
                trees.Add(Path.Combine(win, sub));
            exact.Add(win);
            exact.Add(Path.Combine(win, "Temp"));
            exact.Add(Path.Combine(win, "Prefetch"));
            exact.Add(Path.Combine(win, "Logs"));
            exact.Add(Path.Combine(win, "SoftwareDistribution"));
        }

        foreach (var p in new[] { KnownPaths.ProgramFiles, KnownPaths.ProgramFilesX86, Environment.GetEnvironmentVariable("ProgramW6432") })
            if (!string.IsNullOrEmpty(p)) trees.Add(p);

        if (!string.IsNullOrEmpty(sysRoot))
        {
            foreach (var sub in new[] { "Recovery", "System Volume Information", "Boot", "EFI", "$WinREAgent" })
                trees.Add(Path.Combine(sysRoot, sub));
            exact.Add(Path.Combine(sysRoot, "Users"));
            exact.Add(Path.Combine(sysRoot, "ProgramData"));
        }

        // SpaceGuard itself
        trees.Add(AppContext.BaseDirectory);
        trees.Add(KnownPaths.AppDataFolder);

        exact.Add(KnownPaths.UserProfile);
        exact.Add(KnownPaths.LocalAppData);
        exact.Add(KnownPaths.RoamingAppData);
        exact.Add(KnownPaths.ProgramData);
        exact.Add(KnownPaths.UserTemp);
        exact.Add(Path.Combine(KnownPaths.LocalAppData, "Temp"));

        var patterns = new[] { "pagefile.sys", "swapfile.sys", "hiberfil.sys", "bootmgr", "BOOTNXT", "ntuser.dat*", "UsrClass.dat*", "desktop.ini" };
        return new CriticalPaths(trees, exact, patterns);
    }

    private sealed record Snapshot(
        List<(string Root, ProtectedRule Rule)> FolderRules,
        List<ProtectedRule> NameRules,
        List<ProtectedRule> PatternRules,
        List<string> NeverClean,
        List<string> CriticalTrees,
        List<string> CriticalExact,
        List<string> CriticalFilePatterns,
        int ActiveRuleCount);
}

/// <summary>Non-negotiable locations: whole trees, exact folders (contents allowed) and file name patterns.</summary>
public sealed record CriticalPaths(IReadOnlyList<string> Trees, IReadOnlyList<string> Exact, IReadOnlyList<string> FilePatterns)
{
    public static readonly CriticalPaths Empty = new(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());
}
