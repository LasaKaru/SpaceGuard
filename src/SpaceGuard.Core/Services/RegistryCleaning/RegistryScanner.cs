using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.RegistryCleaning;

/// <summary>
/// Finds registry entries that point at files or folders that no longer exist. Deliberately conservative:
/// only well-known locations are examined, and anything that can't be verified is left alone.
/// </summary>
public sealed class RegistryScanner
{
    internal const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    internal const string Uninstall32 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";
    internal const string SharedDlls = @"SOFTWARE\Microsoft\Windows\CurrentVersion\SharedDLLs";
    internal const string SharedDlls32 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\SharedDLLs";
    internal const string AppPaths = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths";
    internal const string AppPaths32 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths";
    internal const string Run = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    internal const string Run32 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    internal const string MuiCache = @"SOFTWARE\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache";
    internal const string InstallerFolders = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\Folders";
    internal const string Help = @"SOFTWARE\Microsoft\Windows\Help";
    internal const string HtmlHelp = @"SOFTWARE\Microsoft\Windows\HTML Help";

    /// <summary>Executables that are always resolved by Windows itself; entries using them aren't judged by path.</summary>
    private static readonly HashSet<string> SystemLaunchers = new(StringComparer.OrdinalIgnoreCase)
    {
        "msiexec.exe", "rundll32.exe", "regsvr32.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "wscript.exe", "cscript.exe", "explorer.exe", "mshta.exe",
    };

    private readonly IRegistryAccess _reg;
    private readonly IPathProbe _probe;

    public RegistryScanner(IRegistryAccess reg, IPathProbe probe)
    {
        _reg = reg;
        _probe = probe;
    }

    public IReadOnlyList<RegistryIssue> Scan(CancellationToken ct = default)
    {
        var issues = new List<RegistryIssue>();
        void Add(IEnumerable<RegistryIssue> found)
        {
            ct.ThrowIfCancellationRequested();
            issues.AddRange(found);
        }

        Add(ScanSharedDlls(SharedDlls));
        Add(ScanSharedDlls(SharedDlls32));
        Add(ScanUninstall(RegHive.LocalMachine, Uninstall));
        Add(ScanUninstall(RegHive.LocalMachine, Uninstall32));
        Add(ScanUninstall(RegHive.CurrentUser, Uninstall));
        Add(ScanAppPaths(RegHive.LocalMachine, AppPaths));
        Add(ScanAppPaths(RegHive.LocalMachine, AppPaths32));
        Add(ScanAppPaths(RegHive.CurrentUser, AppPaths));
        Add(ScanRun(RegHive.CurrentUser, Run));
        Add(ScanRun(RegHive.LocalMachine, Run));
        Add(ScanRun(RegHive.LocalMachine, Run32));
        Add(ScanMuiCache());
        Add(ScanInstallerFolders());
        Add(ScanHelp(Help));
        Add(ScanHelp(HtmlHelp));

        return issues
            .GroupBy(i => i.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderBy(i => i.Kind).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private bool Missing(string? path) => RegistryPaths.IsMissing(path, _probe);

    private IEnumerable<RegistryIssue> ScanSharedDlls(string key)
    {
        foreach (var name in _reg.GetValueNames(RegHive.LocalMachine, key))
        {
            if (!Missing(name)) continue;
            yield return new RegistryIssue
            {
                Kind = RegistryIssueKind.MissingSharedDll, Hive = RegHive.LocalMachine, KeyPath = key, ValueName = name,
                Title = Path.GetFileName(name.Replace('\\', '/')), Detail = "Shared component reference to a missing file", MissingPath = name,
            };
        }
    }

    private IEnumerable<RegistryIssue> ScanUninstall(RegHive hive, string key)
    {
        foreach (var sub in _reg.GetSubKeyNames(hive, key))
        {
            var path = $"{key}\\{sub}";
            if (_reg.GetValue(hive, path, "DisplayName") is not string name || string.IsNullOrWhiteSpace(name)) continue;
            if (_reg.GetValue(hive, path, "UninstallString") is not string uninstall || string.IsNullOrWhiteSpace(uninstall)) continue;
            if (_reg.GetValue(hive, path, "WindowsInstaller") is int wi && wi == 1) continue; // MSI entries belong to Windows Installer

            var exe = RegistryPaths.ExecutableOf(uninstall);
            if (exe is null || SystemLaunchers.Contains(Path.GetFileName(exe.Replace('\\', '/')))) continue;
            if (!Missing(exe)) continue;

            // Only obsolete when the program folder is gone too (an installer may keep its uninstaller elsewhere).
            var location = _reg.GetValue(hive, path, "InstallLocation") as string;
            if (!string.IsNullOrWhiteSpace(location) && !Missing(location)) continue;

            yield return new RegistryIssue
            {
                Kind = RegistryIssueKind.ObsoleteSoftware, Hive = hive, KeyPath = path,
                Title = name.Trim(), Detail = "Listed as installed, but its uninstaller and files are gone", MissingPath = exe,
            };
        }
    }

    private IEnumerable<RegistryIssue> ScanAppPaths(RegHive hive, string key)
    {
        foreach (var sub in _reg.GetSubKeyNames(hive, key))
        {
            var path = $"{key}\\{sub}";
            var target = _reg.GetValue(hive, path, string.Empty) as string;
            if (!Missing(target)) continue;
            yield return new RegistryIssue
            {
                Kind = RegistryIssueKind.InvalidAppPath, Hive = hive, KeyPath = path,
                Title = sub, Detail = "Application shortcut (App Paths) to a missing program", MissingPath = target,
            };
        }
    }

    private IEnumerable<RegistryIssue> ScanRun(RegHive hive, string key)
    {
        foreach (var name in _reg.GetValueNames(hive, key))
        {
            var exe = RegistryPaths.ExecutableOf(_reg.GetValue(hive, key, name) as string);
            if (exe is null || !Missing(exe)) continue;
            yield return new RegistryIssue
            {
                Kind = RegistryIssueKind.BrokenStartupEntry, Hive = hive, KeyPath = key, ValueName = name,
                Title = string.IsNullOrEmpty(name) ? "(default)" : name, Detail = "Starts with Windows, but the program is missing", MissingPath = exe,
            };
        }
    }

    private IEnumerable<RegistryIssue> ScanMuiCache()
    {
        foreach (var name in _reg.GetValueNames(RegHive.CurrentUser, MuiCache))
        {
            var file = MuiCachePath(name);
            if (file is null || !Missing(file)) continue;
            yield return new RegistryIssue
            {
                Kind = RegistryIssueKind.MuiCache, Hive = RegHive.CurrentUser, KeyPath = MuiCache, ValueName = name,
                Title = Path.GetFileName(file.Replace('\\', '/')), Detail = "Cached program name for a program that no longer exists", MissingPath = file,
            };
        }
    }

    /// <summary>MuiCache value names look like "C:\App\app.exe.FriendlyAppName"; returns the program path.</summary>
    internal static string? MuiCachePath(string valueName)
    {
        if (string.IsNullOrEmpty(valueName) || valueName.StartsWith('@')) return null;
        foreach (var ext in new[] { ".exe", ".dll", ".com" })
        {
            var idx = valueName.LastIndexOf(ext + ".", StringComparison.OrdinalIgnoreCase);
            if (idx > 0) return valueName[..(idx + ext.Length)];
            if (valueName.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) return valueName;
        }
        return null;
    }

    private IEnumerable<RegistryIssue> ScanInstallerFolders()
    {
        foreach (var name in _reg.GetValueNames(RegHive.LocalMachine, InstallerFolders))
        {
            if (!Missing(name)) continue;
            yield return new RegistryIssue
            {
                Kind = RegistryIssueKind.MissingInstallerFolder, Hive = RegHive.LocalMachine, KeyPath = InstallerFolders, ValueName = name,
                Title = name.TrimEnd('\\'), Detail = "Windows Installer reference to a folder that was removed", MissingPath = name,
            };
        }
    }

    private IEnumerable<RegistryIssue> ScanHelp(string key)
    {
        foreach (var name in _reg.GetValueNames(RegHive.LocalMachine, key))
        {
            if (_reg.GetValue(RegHive.LocalMachine, key, name) is not string folder || string.IsNullOrWhiteSpace(folder)) continue;
            var file = folder.TrimEnd('\\') + "\\" + name;
            if (!Missing(file)) continue;
            yield return new RegistryIssue
            {
                Kind = RegistryIssueKind.MissingHelpFile, Hive = RegHive.LocalMachine, KeyPath = key, ValueName = name,
                Title = name, Detail = "Help file reference to a missing file", MissingPath = file,
            };
        }
    }

    /// <summary>Re-checks one issue right before fixing: the entry must still exist and its target must still be missing.</summary>
    public bool StillValid(RegistryIssue issue)
    {
        if (!_reg.KeyExists(issue.Hive, issue.KeyPath)) return false;
        if (issue.ValueName is not null && !_reg.GetValueNames(issue.Hive, issue.KeyPath).Contains(issue.ValueName, StringComparer.OrdinalIgnoreCase)) return false;
        return issue.MissingPath is null || Missing(issue.MissingPath);
    }
}
