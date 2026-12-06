using System.Text.RegularExpressions;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Protection;
using SpaceGuard.Core.Services.RegistryCleaning;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Apps;

/// <summary>A folder an uninstalled app left behind.</summary>
public sealed record LeftoverFolder(string Path, long Bytes, int Files, string Reason);

/// <summary>What an uninstalled app left behind: folders (to the Recycle Bin) and its own settings keys (backed up first).</summary>
public sealed record LeftoverScan(InstalledApp App, IReadOnlyList<LeftoverFolder> Folders, IReadOnlyList<RegistryIssue> RegistryKeys)
{
    public long TotalBytes => Folders.Sum(f => f.Bytes);
    public bool IsEmpty => Folders.Count == 0 && RegistryKeys.Count == 0;
}

public sealed record LeftoverCleanResult(CleanResult? Files, RegistryFixResult? Registry)
{
    public long FreedBytes => Files?.FreedBytes ?? 0;
    public int RemovedFolders => Files?.RemovedCount ?? 0;
    public int RemovedKeys => Registry?.Fixed ?? 0;
    public int Failed => (Files?.FailedCount ?? 0) + (Registry?.Failed ?? 0);
    public bool DryRun => Files?.DryRun ?? Registry?.DryRun ?? false;
}

/// <summary>Where apps usually keep their files. Overridable for tests.</summary>
public sealed record LeftoverRoots(
    string? ProgramFiles, string? ProgramFilesX86, string? AppData, string? LocalAppData, string? ProgramData)
{
    public static LeftoverRoots FromEnvironment()
    {
        static string? Get(Environment.SpecialFolder f)
        {
            var p = Environment.GetFolderPath(f);
            return string.IsNullOrEmpty(p) ? null : p;
        }

        var x86 = Get(Environment.SpecialFolder.ProgramFilesX86);
        var pf = Get(Environment.SpecialFolder.ProgramFiles);
        return new LeftoverRoots(pf, x86 != null && pf != null && PathUtil.Comparer.Equals(x86, pf) ? null : x86,
            Get(Environment.SpecialFolder.ApplicationData), Get(Environment.SpecialFolder.LocalApplicationData), Get(Environment.SpecialFolder.CommonApplicationData));
    }

    public IEnumerable<string> All => new[] { ProgramFiles, ProgramFilesX86, AppData, LocalAppData, ProgramData }.Where(r => r is not null)!;
}

public interface IAppLeftoverService
{
    /// <summary>Waits until the app's uninstall entry is gone (the uninstaller finished). False on timeout.</summary>
    Task<bool> WaitForRemovalAsync(InstalledApp app, TimeSpan timeout, CancellationToken ct = default);

    /// <summary>
    /// Finds folders and settings keys named exactly after the app (or publisher\app). Anything shared with an app
    /// that is still installed, protected, or outside the usual app locations is never suggested.
    /// </summary>
    Task<LeftoverScan> FindAsync(InstalledApp app, IReadOnlyList<InstalledApp> stillInstalled, CancellationToken ct = default);

    /// <summary>Folders go to the Recycle Bin; registry keys are backed up to a .reg file first.</summary>
    Task<LeftoverCleanResult> RemoveAsync(InstalledApp app, IReadOnlyList<LeftoverFolder> folders, IReadOnlyList<RegistryIssue> keys, CancellationToken ct = default);
}

public sealed class AppLeftoverService : IAppLeftoverService
{
    public const string CategoryId = "app-leftovers";

    /// <summary>Names that are never treated as belonging to a single app.</summary>
    private static readonly HashSet<string> GenericNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Microsoft Corporation", "Windows", "Common Files", "Temp", "Tmp", "Programs", "Packages", "Package Cache", "Installer",
        "Google", "Mozilla", "Adobe", "Intel", "Intel Corporation", "NVIDIA", "NVIDIA Corporation", "AMD", "Advanced Micro Devices", "Apple", "Apple Inc.",
        "Oracle", "Classes", "Policies", "Clients", "RegisteredApplications", "WOW6432Node", "Wow6432Node", "Software", "Update", "Updates",
        "Application Data", "Local", "LocalLow", "Roaming", "Users", "Default", "Public", "Tools", "Data", "Games", "App", "Apps", "Setup",
        "Program Files", "Shared", "Cache", "Caches", "Logs", "Settings", "Config", "Desktop", "Documents", "Downloads", "Uninstall", "Unknown",
        "Runtime", "Runtimes", "Driver", "Drivers", "System", "System32", "Common", "Components", "Plugins", "Extensions", "Help", "Support",
        "Microsoft Visual C++", "Visual Studio", "dotnet", ".NET", "Windows Kits", "Reference Assemblies", "MSBuild", "IIS", "SQL Server",
        "Steam", "Epic Games", "Origin", "Ubisoft", "EA Games", "Electronic Arts", "Valve", "Realtek", "Dell", "HP", "Lenovo", "ASUS",
    };

    private static readonly char[] BadNameChars = { '<', '>', ':', '"', '/', '\\', '|', '?', '*', '\0' };

    private readonly IRegistryAccess _reg;
    private readonly IProtectionService _protection;
    private readonly ICleaningService _cleaning;
    private readonly IRegistryCleanerService _registryCleaner;
    private readonly ISettingsService _settings;
    private readonly ILogService _log;
    private readonly LeftoverRoots _roots;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public AppLeftoverService(IProtectionService protection, ICleaningService cleaning, IRegistryCleanerService registryCleaner,
        ISettingsService settings, ILogService log)
        : this(new WindowsRegistryAccess(), protection, cleaning, registryCleaner, settings, log, LeftoverRoots.FromEnvironment(), Task.Delay)
    {
    }

    internal AppLeftoverService(IRegistryAccess reg, IProtectionService protection, ICleaningService cleaning, IRegistryCleanerService registryCleaner,
        ISettingsService settings, ILogService log, LeftoverRoots roots, Func<TimeSpan, CancellationToken, Task> delay)
    {
        _reg = reg;
        _protection = protection;
        _cleaning = cleaning;
        _registryCleaner = registryCleaner;
        _settings = settings;
        _log = log;
        _roots = roots;
        _delay = delay;
    }

    // ------------------------------------------------------------------ waiting

    /// <summary>Maps an <see cref="InstalledApp.Id"/> ("LocalMachine\Registry32\{key}") to its uninstall key.</summary>
    internal static (RegHive Hive, string Path)? UninstallKeyOf(InstalledApp app)
    {
        var parts = app.Id.Split('\\', 3);
        if (parts.Length != 3 || parts[2].Length == 0) return null;
        var hive = parts[0].Equals("LocalMachine", StringComparison.OrdinalIgnoreCase) ? RegHive.LocalMachine
            : parts[0].Equals("CurrentUser", StringComparison.OrdinalIgnoreCase) ? RegHive.CurrentUser
            : (RegHive?)null;
        if (hive is null) return null;
        var parent = hive == RegHive.LocalMachine && parts[1].Equals("Registry32", StringComparison.OrdinalIgnoreCase)
            ? RegistryScanner.Uninstall32
            : RegistryScanner.Uninstall;
        return (hive.Value, $"{parent}\\{parts[2]}");
    }

    public async Task<bool> WaitForRemovalAsync(InstalledApp app, TimeSpan timeout, CancellationToken ct = default)
    {
        if (UninstallKeyOf(app) is not { } key) return false;
        var waited = TimeSpan.Zero;
        var step = TimeSpan.FromSeconds(2);
        while (waited < timeout)
        {
            ct.ThrowIfCancellationRequested();
            bool exists;
            try
            {
                exists = _reg.KeyExists(key.Hive, key.Path);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                exists = true;
            }
            if (!exists) return true;
            await _delay(step, ct).ConfigureAwait(false);
            waited += step;
        }
        return false;
    }

    // ------------------------------------------------------------------ names

    /// <summary>"Foo Editor 2.4.1 (x64)" → ["Foo Editor 2.4.1 (x64)", "Foo Editor"].</summary>
    internal static IReadOnlyList<string> NameCandidates(string? name)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(name)) return result;
        var current = name.Trim();
        Add(result, current);
        string previous;
        do
        {
            previous = current;
            current = Regex.Replace(current, @"\s*[\(\[][^\)\]]*[\)\]]\s*$", "").Trim();
            current = Regex.Replace(current, @"\s*[-–]?\s*(v(ersion)?\s*)?\d+([.\-_]\d+)*[a-z]?$", "", RegexOptions.IgnoreCase).Trim();
            current = Regex.Replace(current, @"\s+(x64|x86|64-bit|32-bit|amd64|arm64)$", "", RegexOptions.IgnoreCase).Trim();
        }
        while (current != previous && current.Length > 0);
        Add(result, current);
        return result;
    }

    /// <summary>"Foo Software, Inc." → ["Foo Software, Inc.", "Foo Software"].</summary>
    internal static IReadOnlyList<string> PublisherCandidates(string? publisher)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(publisher)) return result;
        var p = publisher.Trim();
        Add(result, p);
        Add(result, Regex.Replace(p, @",?\s+(Inc\.?|Ltd\.?|LLC|L\.L\.C\.|GmbH|Corporation|Corp\.?|Co\.?|Limited|S\.A\.|AB|B\.V\.|AG|SAS|S\.r\.l\.|Pty\.? Ltd\.?)$", "",
            RegexOptions.IgnoreCase).Trim());
        return result;
    }

    private static void Add(List<string> list, string candidate)
    {
        if (candidate.Length < 3 || GenericNames.Contains(candidate) || candidate.IndexOfAny(BadNameChars) >= 0 || candidate.Trim('.').Length == 0) return;
        if (!list.Contains(candidate, StringComparer.OrdinalIgnoreCase)) list.Add(candidate);
    }

    // ------------------------------------------------------------------ finding

    public Task<LeftoverScan> FindAsync(InstalledApp app, IReadOnlyList<InstalledApp> stillInstalled, CancellationToken ct = default) =>
        Task.Run(() => Find(app, stillInstalled, ct), ct);

    internal LeftoverScan Find(InstalledApp app, IReadOnlyList<InstalledApp> stillInstalled, CancellationToken ct)
    {
        var others = stillInstalled.Where(a => !ReferenceEquals(a, app) && a.Id != app.Id).ToList();
        // A name another installed app also answers to is shared, never ours to remove.
        var otherNames = new HashSet<string>(others.SelectMany(o => NameCandidates(o.Name).Concat(PublisherCandidates(o.Publisher))),
            StringComparer.OrdinalIgnoreCase);
        var otherLocations = others.Select(o => o.InstallLocation).Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => PathUtil.Normalize(l)).ToList();

        var names = NameCandidates(app.Name).Where(n => !otherNames.Contains(n)).ToList();
        var publishers = PublisherCandidates(app.Publisher);

        var folders = FindFolders(app, names, publishers, otherLocations, ct);
        var keys = FindKeys(app, names, publishers, ct);
        _log.Info($"Leftovers for {app.Name}: {folders.Count} folders, {keys.Count} registry keys.");
        return new LeftoverScan(app, folders, keys);
    }

    private List<LeftoverFolder> FindFolders(InstalledApp app, IReadOnlyList<string> names, IReadOnlyList<string> publishers,
        IReadOnlyList<string> otherLocations, CancellationToken ct)
    {
        var candidates = new List<(string Path, string Reason)>();
        void Under(string? root, string label)
        {
            if (root is null) return;
            foreach (var n in names)
            {
                candidates.Add((Path.Combine(root, n), label));
                foreach (var p in publishers)
                    if (!p.Equals(n, StringComparison.OrdinalIgnoreCase)) candidates.Add((Path.Combine(root, p, n), label));
            }
        }

        Under(_roots.ProgramFiles, "Program files");
        Under(_roots.ProgramFilesX86, "Program files (x86)");
        Under(_roots.AppData, "Settings (Roaming)");
        Under(_roots.LocalAppData, "Local data");
        if (_roots.LocalAppData is { } local) Under(Path.Combine(local, "Programs"), "Program files (per user)");
        Under(_roots.ProgramData, "Shared data");

        // The install folder the app itself reported, if it sits inside one of the usual roots.
        if (!string.IsNullOrWhiteSpace(app.InstallLocation))
        {
            var loc = app.InstallLocation.Trim().Trim('"').TrimEnd('\\', '/');
            if (_roots.All.Any(r => IsStrictlyUnder(loc, r))) candidates.Insert(0, (loc, "Install folder"));
        }

        var result = new List<LeftoverFolder>();
        foreach (var (path, reason) in candidates)
        {
            ct.ThrowIfCancellationRequested();
            if (!Directory.Exists(path)) continue;
            var normalized = PathUtil.Normalize(path);
            if (result.Any(r => PathUtil.IsSameOrUnder(normalized, PathUtil.Normalize(r.Path)))) continue;
            if (_roots.All.Any(r => PathUtil.Comparer.Equals(PathUtil.Normalize(r), normalized))) continue;
            // Shared with something still installed (either direction).
            if (otherLocations.Any(o => PathUtil.IsSameOrUnder(o, normalized) || PathUtil.IsSameOrUnder(normalized, o))) continue;
            if (_protection.Check(path, isDirectory: true).IsProtected) continue;

            var (bytes, files, _) = FastFileEnumerator.Measure(path, _protection.ShouldRecurse, ct);
            result.RemoveAll(r => PathUtil.IsSameOrUnder(PathUtil.Normalize(r.Path), normalized));
            result.Add(new LeftoverFolder(path, bytes, files, reason));
        }
        return result;
    }

    private static bool IsStrictlyUnder(string path, string root)
    {
        var p = PathUtil.Normalize(path);
        var r = PathUtil.Normalize(root);
        return PathUtil.IsSameOrUnder(p, r) && !PathUtil.Comparer.Equals(p, r);
    }

    private List<RegistryIssue> FindKeys(InstalledApp app, IReadOnlyList<string> names, IReadOnlyList<string> publishers, CancellationToken ct)
    {
        var bases = new List<(RegHive Hive, string Base)>
        {
            (RegHive.CurrentUser, "SOFTWARE"),
            (RegHive.LocalMachine, "SOFTWARE"),
            (RegHive.LocalMachine, @"SOFTWARE\WOW6432Node"),
        };

        var result = new List<RegistryIssue>();
        foreach (var (hive, root) in bases)
        {
            foreach (var n in names)
            {
                var paths = new List<string> { $"{root}\\{n}" };
                paths.AddRange(publishers.Where(p => !p.Equals(n, StringComparison.OrdinalIgnoreCase)).Select(p => $"{root}\\{p}\\{n}"));
                foreach (var path in paths)
                {
                    ct.ThrowIfCancellationRequested();
                    bool exists;
                    try
                    {
                        exists = _reg.KeyExists(hive, path);
                    }
                    catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
                    {
                        continue;
                    }
                    if (!exists) continue;

                    var issue = new RegistryIssue
                    {
                        Kind = RegistryIssueKind.AppLeftover,
                        Hive = hive,
                        KeyPath = path,
                        Title = app.Name,
                        Detail = $"Settings key left behind by {app.Name}",
                    };
                    if (!RegistrySafety.CanFix(issue)) continue;
                    if (result.Any(r => r.Hive == hive && (path.StartsWith(r.KeyPath + "\\", StringComparison.OrdinalIgnoreCase)
                                                           || r.KeyPath.Equals(path, StringComparison.OrdinalIgnoreCase)))) continue;
                    result.RemoveAll(r => r.Hive == hive && r.KeyPath.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase));
                    result.Add(issue);
                }
            }
        }
        return result;
    }

    // ------------------------------------------------------------------ removing

    public async Task<LeftoverCleanResult> RemoveAsync(InstalledApp app, IReadOnlyList<LeftoverFolder> folders, IReadOnlyList<RegistryIssue> keys,
        CancellationToken ct = default)
    {
        var dryRun = _settings.Current.DryRunMode;
        CleanResult? files = null;
        if (folders.Count > 0)
        {
            var items = folders.Select(f => new ScanItem
            {
                Path = f.Path,
                CategoryId = CategoryId,
                Size = f.Bytes,
                FileCount = f.Files,
                Action = ItemActionKind.DeleteDirectory,
                Detail = f.Reason,
            }).ToList();
            files = await _cleaning.CleanAsync(items, new CleanOptions { Mode = DeleteMode.RecycleBin, DryRun = dryRun }, null, ct).ConfigureAwait(false);

            if (!dryRun)
            {
                // Tidy a now-empty publisher folder (e.g. AppData\Vendor after AppData\Vendor\App went), never a root.
                var publishers = PublisherCandidates(app.Publisher);
                foreach (var parent in folders.Select(f => Path.GetDirectoryName(f.Path)).Where(p => p is not null).Distinct(PathUtil.Comparer))
                    if (publishers.Contains(Path.GetFileName(parent!), StringComparer.OrdinalIgnoreCase)) TryRemoveEmptyPublisherFolder(parent!);
            }
        }

        RegistryFixResult? registry = null;
        if (keys.Count > 0) registry = await _registryCleaner.FixAsync(keys, ct).ConfigureAwait(false);

        _log.Info($"Leftover cleanup for {app.Name}: {files?.RemovedCount ?? 0} folders, {registry?.Fixed ?? 0} keys{(dryRun ? " (dry run)" : "")}.");
        return new LeftoverCleanResult(files, registry);
    }

    private void TryRemoveEmptyPublisherFolder(string folder)
    {
        try
        {
            if (_roots.All.Any(r => PathUtil.Comparer.Equals(PathUtil.Normalize(r), PathUtil.Normalize(folder)))) return;
            if (!_roots.All.Any(r => IsStrictlyUnder(folder, r))) return;
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
