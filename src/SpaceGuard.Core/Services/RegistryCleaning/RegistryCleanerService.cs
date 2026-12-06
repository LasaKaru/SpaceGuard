using System.Text;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.RegistryCleaning;

public interface IRegistryCleanerService
{
    Task<IReadOnlyList<RegistryIssue>> ScanAsync(CancellationToken ct = default);

    /// <summary>Backs everything up to a .reg file first, re-checks each entry, then removes it. Nothing is removed if the backup fails.</summary>
    Task<RegistryFixResult> FixAsync(IReadOnlyList<RegistryIssue> issues, CancellationToken ct = default);

    IReadOnlyList<RegistryBackup> GetBackups();
    Task<(bool Success, string? Error)> RestoreAsync(RegistryBackup backup, CancellationToken ct = default);
    void DeleteBackup(RegistryBackup backup);
    void Ignore(RegistryIssue issue);
    string BackupFolder { get; }
}

/// <summary>Rules that keep registry cleaning inside a small, well-understood area.</summary>
public static class RegistrySafety
{
    private static readonly string[] WholeKeyParents =
    {
        RegistryScanner.Uninstall, RegistryScanner.Uninstall32, RegistryScanner.AppPaths, RegistryScanner.AppPaths32,
    };

    private static readonly string[] ValueKeys =
    {
        RegistryScanner.SharedDlls, RegistryScanner.SharedDlls32, RegistryScanner.Run, RegistryScanner.Run32, RegistryScanner.MuiCache,
        RegistryScanner.InstallerFolders, RegistryScanner.Help, RegistryScanner.HtmlHelp,
    };

    /// <summary>Roots that leftover cleanup must never remove whole (shared by many apps or by Windows).</summary>
    private static readonly string[] SharedRoots =
    {
        @"SOFTWARE\Microsoft", @"SOFTWARE\Classes", @"SOFTWARE\Policies", @"SOFTWARE\Wow6432Node", @"SOFTWARE\WOW6432Node\Microsoft",
        @"SOFTWARE\WOW6432Node\Classes", @"SOFTWARE\WOW6432Node\Policies", @"SOFTWARE\RegisteredApplications", @"SOFTWARE\Clients", @"SOFTWARE\Intel",
        @"SOFTWARE\NVIDIA Corporation", @"SOFTWARE\Google", @"SOFTWARE\Mozilla", @"SOFTWARE\Adobe", @"SOFTWARE\Oracle", @"SOFTWARE\Apple Inc.",
    };

    public static bool CanFix(RegistryIssue issue)
    {
        var path = issue.KeyPath.TrimEnd('\\');
        if (!path.StartsWith(@"SOFTWARE\", StringComparison.OrdinalIgnoreCase) || path.Contains("..", StringComparison.Ordinal)) return false;

        if (!issue.IsWholeKey)
            return ValueKeys.Any(k => k.Equals(path, StringComparison.OrdinalIgnoreCase));

        var parent = path[..path.LastIndexOf('\\')];
        if (WholeKeyParents.Any(k => k.Equals(parent, StringComparison.OrdinalIgnoreCase))) return true;

        if (issue.Kind != RegistryIssueKind.AppLeftover) return false;
        // Leftovers: a vendor/app key, never a shared root itself or anything inside Microsoft/Classes/Policies.
        if (SharedRoots.Any(r => r.Equals(path, StringComparison.OrdinalIgnoreCase))) return false;
        var inside = new[] { @"SOFTWARE\Microsoft\", @"SOFTWARE\Classes\", @"SOFTWARE\Policies\", @"SOFTWARE\WOW6432Node\Microsoft\", @"SOFTWARE\WOW6432Node\Classes\", @"SOFTWARE\WOW6432Node\Policies\" };
        if (inside.Any(r => path.StartsWith(r, StringComparison.OrdinalIgnoreCase))) return false;
        return path.Count(c => c == '\\') >= 1;
    }
}

public sealed class RegistryCleanerService : IRegistryCleanerService
{
    private readonly IRegistryAccess _reg;
    private readonly IPathProbe _probe;
    private readonly ISettingsService _settings;
    private readonly ILogService _log;
    private readonly Func<string, CancellationToken, Task<ProcessResult>> _import;
    private readonly Func<DateTime> _clock;

    public RegistryCleanerService(ISettingsService settings, ILogService log)
        : this(new WindowsRegistryAccess(), new FileSystemPathProbe(), settings, log,
            (file, ct) => ProcessRunner.RunAsync("reg.exe", $"import \"{file}\"", TimeSpan.FromMinutes(2), ct), () => DateTime.Now)
    {
    }

    internal RegistryCleanerService(IRegistryAccess reg, IPathProbe probe, ISettingsService settings, ILogService log,
        Func<string, CancellationToken, Task<ProcessResult>> import, Func<DateTime> clock)
    {
        _reg = reg;
        _probe = probe;
        _settings = settings;
        _log = log;
        _import = import;
        _clock = clock;
    }

    public string BackupFolder => Path.Combine(_settings.DataFolder, "registry-backups");

    public Task<IReadOnlyList<RegistryIssue>> ScanAsync(CancellationToken ct = default) => Task.Run<IReadOnlyList<RegistryIssue>>(() =>
    {
        var ignored = new HashSet<string>(_settings.Current.RegistryIgnore, StringComparer.OrdinalIgnoreCase);
        var issues = new RegistryScanner(_reg, _probe).Scan(ct)
            .Where(i => !ignored.Contains(i.Id) && RegistrySafety.CanFix(i))
            .ToList();
        _log.Info($"Registry scan: {issues.Count} issues.");
        return issues;
    }, ct);

    public Task<RegistryFixResult> FixAsync(IReadOnlyList<RegistryIssue> issues, CancellationToken ct = default) => Task.Run(() =>
    {
        var messages = new List<string>();
        var scanner = new RegistryScanner(_reg, _probe);
        var dryRun = _settings.Current.DryRunMode;

        var valid = new List<RegistryIssue>();
        var skipped = 0;
        foreach (var issue in issues)
        {
            if (!RegistrySafety.CanFix(issue))
            {
                skipped++;
                messages.Add($"Not allowed: {issue.FullKey}");
            }
            else if (!scanner.StillValid(issue)) skipped++;
            else valid.Add(issue);
        }
        if (valid.Count == 0) return new RegistryFixResult(0, skipped, 0, null, dryRun, messages);

        // 1. Backup. If this fails, stop: nothing is removed without a way back.
        string backupPath;
        try
        {
            Directory.CreateDirectory(BackupFolder);
            var now = _clock();
            backupPath = Path.Combine(BackupFolder, $"SpaceGuard-registry-{now:yyyyMMdd-HHmmss}.reg");
            File.WriteAllText(backupPath, RegFileWriter.Build(_reg, valid, now), Encoding.Unicode);
        }
        catch (Exception ex)
        {
            _log.Error("Registry backup failed; nothing was changed.", ex);
            return new RegistryFixResult(0, issues.Count, 0, null, dryRun, new[] { $"Backup failed, nothing was changed: {ex.Message}" });
        }

        if (dryRun)
            return new RegistryFixResult(valid.Count, skipped, 0, backupPath, true, messages);

        // 2. Remove.
        int done = 0, failed = 0;
        var failedIds = new List<string>();
        foreach (var issue in valid)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (issue.IsWholeKey) _reg.DeleteKeyTree(issue.Hive, issue.KeyPath);
                else _reg.DeleteValue(issue.Hive, issue.KeyPath, issue.ValueName!);
                done++;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
            {
                failed++;
                failedIds.Add(issue.Id);
                messages.Add($"{issue.Title}: needs administrator rights");
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or PlatformNotSupportedException)
            {
                failed++;
                failedIds.Add(issue.Id);
                messages.Add($"{issue.Title}: {ex.Message}");
            }
        }
        _log.Info($"Registry fix: {done} removed, {failed} failed, {skipped} skipped. Backup: {backupPath}");
        return new RegistryFixResult(done, skipped, failed, backupPath, false, messages) { FailedIds = failedIds };
    }, ct);

    public IReadOnlyList<RegistryBackup> GetBackups()
    {
        if (!Directory.Exists(BackupFolder)) return Array.Empty<RegistryBackup>();
        return Directory.EnumerateFiles(BackupFolder, "*.reg")
            .Select(f =>
            {
                var info = new FileInfo(f);
                int entries;
                try
                {
                    entries = RegFileWriter.ReadEntryCount(File.ReadAllText(f));
                }
                catch (IOException)
                {
                    entries = 0;
                }
                return new RegistryBackup(f, info.LastWriteTime, entries, info.Length);
            })
            .OrderByDescending(b => b.Created)
            .ToList();
    }

    public async Task<(bool Success, string? Error)> RestoreAsync(RegistryBackup backup, CancellationToken ct = default)
    {
        if (!File.Exists(backup.Path)) return (false, "The backup file no longer exists.");
        var result = await _import(backup.Path, ct).ConfigureAwait(false);
        if (result.Success)
        {
            _log.Info($"Registry backup restored: {backup.Path}");
            return (true, null);
        }
        var error = string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error;
        return (false, string.IsNullOrWhiteSpace(error) ? "reg.exe couldn't import the file (administrator rights may be needed)." : error.Trim());
    }

    public void DeleteBackup(RegistryBackup backup)
    {
        if (File.Exists(backup.Path) && PathUtil.IsSameOrUnder(backup.Path, BackupFolder)) File.Delete(backup.Path);
    }

    public void Ignore(RegistryIssue issue) => _settings.Update(s =>
    {
        if (!s.RegistryIgnore.Contains(issue.Id, StringComparer.OrdinalIgnoreCase)) s.RegistryIgnore.Add(issue.Id);
    });
}
