using System.Diagnostics;
using System.Globalization;
using Microsoft.Win32;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Apps;

public interface IInstalledAppsService
{
    Task<IReadOnlyList<InstalledApp>> GetAppsAsync(CancellationToken ct = default);

    /// <summary>Measures the install folder when the installer didn't report a size. Returns 0 when unknown.</summary>
    Task<long> MeasureAsync(InstalledApp app, CancellationToken ct = default);

    /// <summary>Starts the app's own uninstaller (the user completes it). Nothing is deleted by SpaceGuard.</summary>
    bool LaunchUninstaller(InstalledApp app, out string? error);
}

public sealed class InstalledAppsService : IInstalledAppsService
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private static readonly string[] UpdateReleaseTypes = { "Update", "Hotfix", "Security Update", "Service Pack" };

    private readonly ILogService _log;

    public InstalledAppsService(ILogService log) => _log = log;

    public Task<IReadOnlyList<InstalledApp>> GetAppsAsync(CancellationToken ct = default) => Task.Run<IReadOnlyList<InstalledApp>>(() =>
    {
        var apps = new List<InstalledApp>();
        if (!OperatingSystem.IsWindows()) return apps;

        Read(apps, RegistryHive.LocalMachine, RegistryView.Registry64, AppScope.Machine, is32: false, ct);
        Read(apps, RegistryHive.LocalMachine, RegistryView.Registry32, AppScope.Machine, is32: true, ct);
        Read(apps, RegistryHive.CurrentUser, RegistryView.Default, AppScope.User, is32: false, ct);

        return Deduplicate(apps);
    }, ct);

    private void Read(List<InstalledApp> apps, RegistryHive hive, RegistryView view, AppScope scope, bool is32, CancellationToken ct)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var uninstall = root.OpenSubKey(UninstallKey);
            if (uninstall is null) return;
            foreach (var name in uninstall.GetSubKeyNames())
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var key = uninstall.OpenSubKey(name);
                    if (key is null) continue;
                    var app = FromValues($"{hive}\\{view}\\{name}", v => key.GetValue(v), scope, is32);
                    if (app is not null) apps.Add(app);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.Warn($"Skipped uninstall entry {name}: {ex.Message}");
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warn($"Couldn't read {hive} uninstall list: {ex.Message}");
        }
    }

    /// <summary>Builds an entry from registry values, or null for hidden components and updates.</summary>
    internal static InstalledApp? FromValues(string id, Func<string, object?> get, AppScope scope, bool is32)
    {
        var name = (get("DisplayName") as string)?.Trim();
        if (string.IsNullOrEmpty(name)) return null;
        if (get("SystemComponent") is int sc && sc == 1) return null;
        if (!string.IsNullOrEmpty(get("ParentKeyName") as string)) return null;
        if (get("ReleaseType") is string rt && UpdateReleaseTypes.Contains(rt, StringComparer.OrdinalIgnoreCase)) return null;
        if (name.StartsWith("KB", StringComparison.OrdinalIgnoreCase) && name.Length < 12 && name.Skip(2).All(char.IsDigit)) return null;

        var uninstall = (get("UninstallString") as string)?.Trim();
        var noRemove = get("NoRemove") is int nr && nr == 1;
        var location = (get("InstallLocation") as string)?.Trim().Trim('"');
        var icon = (get("DisplayIcon") as string)?.Trim();

        return new InstalledApp
        {
            Id = id,
            Name = name,
            Publisher = (get("Publisher") as string)?.Trim(),
            Version = (get("DisplayVersion") as string)?.Trim(),
            InstallDate = ParseInstallDate(get("InstallDate") as string),
            ReportedBytes = get("EstimatedSize") is int kb && kb > 0 ? kb * 1024L : 0,
            InstallLocation = string.IsNullOrWhiteSpace(location) ? null : location,
            UninstallCommand = noRemove || string.IsNullOrWhiteSpace(uninstall) ? null : uninstall,
            IconPath = string.IsNullOrWhiteSpace(icon) ? null : icon.Split(',')[0].Trim('"'),
            Scope = scope,
            Is32Bit = is32,
        };
    }

    internal static DateTime? ParseInstallDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        if (DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        // Some installers write locale-formatted dates.
        return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out d) && d.Year > 1990 ? d : null;
    }

    /// <summary>Same app registered in several views (e.g. 32 and 64 bit): keep the most complete entry.</summary>
    internal static IReadOnlyList<InstalledApp> Deduplicate(IEnumerable<InstalledApp> apps) =>
        apps.GroupBy(a => (a.Name.ToUpperInvariant(), (a.Version ?? string.Empty).ToUpperInvariant()))
            .Select(g => g.OrderByDescending(a => a.CanUninstall).ThenByDescending(a => a.ReportedBytes).First())
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    public Task<long> MeasureAsync(InstalledApp app, CancellationToken ct = default) => Task.Run(() =>
    {
        var folder = app.InstallLocation;
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return 0L;
        // Never "measure" a whole drive or a shared root such as Program Files.
        var normalized = PathUtil.Normalize(folder);
        if (PathUtil.IsDriveRoot(normalized) || IsSharedRoot(normalized)) return 0L;
        return FastFileEnumerator.Measure(folder, ct: ct).Bytes;
    }, ct);

    private static bool IsSharedRoot(string folder)
    {
        var roots = new[] { KnownPaths.ProgramFiles, KnownPaths.ProgramFilesX86, KnownPaths.Windows, KnownPaths.UserProfile, KnownPaths.LocalAppData, KnownPaths.RoamingAppData, KnownPaths.ProgramData };
        return roots.Any(r => !string.IsNullOrEmpty(r) && PathUtil.Normalize(r).Equals(folder, PathUtil.Comparison));
    }

    public bool LaunchUninstaller(InstalledApp app, out string? error)
    {
        error = null;
        if (!app.CanUninstall)
        {
            error = "This app doesn't provide an uninstaller.";
            return false;
        }
        try
        {
            var (file, args) = SplitCommand(NormalizeMsiCommand(app.UninstallCommand!));
            _log.Info($"Launching uninstaller for {app.Name}: {file} {args}");
            Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true });
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            error = "The uninstaller was cancelled.";
            return false;
        }
        catch (Exception ex)
        {
            _log.Error($"Couldn't start the uninstaller for {app.Name}.", ex);
            error = ex.Message;
            return false;
        }
    }

    /// <summary>"MsiExec.exe /I{GUID}" opens repair/modify; "/X{GUID}" is the actual uninstall.</summary>
    internal static string NormalizeMsiCommand(string command)
    {
        var trimmed = command.Trim();
        if (!trimmed.Contains("msiexec", StringComparison.OrdinalIgnoreCase)) return trimmed;
        var idx = trimmed.IndexOf("/I{", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) idx = trimmed.IndexOf("/I {", StringComparison.OrdinalIgnoreCase);
        return idx < 0 ? trimmed : trimmed[..idx] + "/X" + trimmed[(idx + 2)..];
    }

    /// <summary>Splits a registry command line into executable and arguments (handles quotes and unquoted paths with spaces).</summary>
    internal static (string File, string Arguments) SplitCommand(string command)
    {
        command = Environment.ExpandEnvironmentVariables(command.Trim());
        if (command.StartsWith('"'))
        {
            var end = command.IndexOf('"', 1);
            if (end > 1) return (command[1..end], command[(end + 1)..].Trim());
            return (command.Trim('"'), string.Empty);
        }

        var exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe > 0)
        {
            var cut = exe + 4;
            return (command[..cut], command[cut..].Trim());
        }

        var space = command.IndexOf(' ');
        return space > 0 ? (command[..space], command[(space + 1)..].Trim()) : (command, string.Empty);
    }
}
