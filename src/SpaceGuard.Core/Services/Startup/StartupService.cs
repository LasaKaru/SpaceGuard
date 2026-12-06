using System.Diagnostics;
using Microsoft.Win32;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Startup;

public interface IStartupService
{
    Task<IReadOnlyList<StartupItem>> GetItemsAsync(CancellationToken ct = default);
    /// <summary>Enables/disables exactly like Task Manager (StartupApproved flags) – fully reversible, nothing is deleted.</summary>
    void SetEnabled(StartupItem item, bool enabled);
}

public sealed class StartupService : IStartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedBase = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    private static readonly string[] HeavyHints =
    {
        "teams", "steam", "discord", "onedrive", "dropbox", "spotify", "adobe", "creative cloud", "epic", "origin", "battle.net",
        "skype", "zoom", "slack", "googledrive", "icloud", "docker", "nvidia", "razer", "logitech", "corsair", "ubisoft", "ea desktop",
    };

    private readonly ILogService _log;

    public StartupService(ILogService log) => _log = log;

    public Task<IReadOnlyList<StartupItem>> GetItemsAsync(CancellationToken ct = default) => Task.Run<IReadOnlyList<StartupItem>>(() =>
    {
        var items = new List<StartupItem>();
        if (!OperatingSystem.IsWindows()) return items;

        ReadRun(items, RegistryHive.CurrentUser, RegistryView.Default, StartupSource.RegistryCurrentUser, "Run");
        ReadRun(items, RegistryHive.LocalMachine, RegistryView.Registry64, StartupSource.RegistryLocalMachine, "Run");
        ReadRun(items, RegistryHive.LocalMachine, RegistryView.Registry32, StartupSource.RegistryLocalMachine32, "Run32");
        ReadFolder(items, Environment.GetFolderPath(Environment.SpecialFolder.Startup), RegistryHive.CurrentUser, StartupSource.StartupFolderUser);
        ReadFolder(items, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), RegistryHive.LocalMachine, StartupSource.StartupFolderCommon);

        return items
            .GroupBy(i => (i.Name, i.Source))
            .Select(g => g.First())
            .OrderByDescending(i => i.IsEnabled)
            .ThenByDescending(i => i.Impact)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }, ct);

    private void ReadRun(List<StartupItem> items, RegistryHive hive, RegistryView view, StartupSource source, string approvedSubKey)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var run = root.OpenSubKey(RunKey);
            if (run is null) return;
            using var approved = RegistryKey.OpenBaseKey(hive, RegistryView.Default).OpenSubKey(ApprovedBase + approvedSubKey);
            foreach (var name in run.GetValueNames())
            {
                if (string.IsNullOrEmpty(name)) continue;
                var command = run.GetValue(name)?.ToString() ?? string.Empty;
                var exe = ExtractExecutable(command);
                items.Add(new StartupItem
                {
                    Name = name,
                    Command = command,
                    Source = source,
                    ExecutablePath = exe,
                    Publisher = GetPublisher(exe),
                    IsEnabled = IsApprovedEnabled(approved?.GetValue(name) as byte[]),
                    Impact = EstimateImpact(name, exe),
                });
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            _log.Warn($"Startup registry {hive}/{view} unreadable: {ex.Message}");
        }
    }

    private void ReadFolder(List<StartupItem> items, string folder, RegistryHive hive, StartupSource source)
    {
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
        try
        {
            using var approved = RegistryKey.OpenBaseKey(hive, RegistryView.Default).OpenSubKey(ApprovedBase + "StartupFolder");
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var fileName = Path.GetFileName(file);
                if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                items.Add(new StartupItem
                {
                    Name = Path.GetFileNameWithoutExtension(file),
                    Command = file,
                    Source = source,
                    ExecutablePath = file,
                    Publisher = file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? GetPublisher(file) : null,
                    IsEnabled = IsApprovedEnabled(approved?.GetValue(fileName) as byte[]),
                    Impact = EstimateImpact(fileName, file),
                });
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            _log.Warn($"Startup folder {folder} unreadable: {ex.Message}");
        }
    }

    public void SetEnabled(StartupItem item, bool enabled)
    {
        if (!OperatingSystem.IsWindows()) return;
        var (hive, sub, valueName) = item.Source switch
        {
            StartupSource.RegistryCurrentUser => (RegistryHive.CurrentUser, "Run", item.Name),
            StartupSource.RegistryLocalMachine => (RegistryHive.LocalMachine, "Run", item.Name),
            StartupSource.RegistryLocalMachine32 => (RegistryHive.LocalMachine, "Run32", item.Name),
            StartupSource.StartupFolderUser => (RegistryHive.CurrentUser, "StartupFolder", Path.GetFileName(item.Command)),
            StartupSource.StartupFolderCommon => (RegistryHive.LocalMachine, "StartupFolder", Path.GetFileName(item.Command)),
            _ => throw new ArgumentOutOfRangeException(nameof(item)),
        };

        using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
        using var key = root.CreateSubKey(ApprovedBase + sub, writable: true)
                        ?? throw new UnauthorizedAccessException("Cannot open StartupApproved key.");
        key.SetValue(valueName, CreateApprovedValue(enabled, DateTime.UtcNow), RegistryValueKind.Binary);
        _log.Info($"Startup item '{item.Name}' {(enabled ? "enabled" : "disabled")}.");
    }

    /// <summary>StartupApproved: first byte even (0x02/0x06) = enabled; odd (0x03/0x01) = disabled. Missing = enabled.</summary>
    internal static bool IsApprovedEnabled(byte[]? value) => value is null || value.Length == 0 || (value[0] & 1) == 0;

    internal static byte[] CreateApprovedValue(bool enabled, DateTime utcNow)
    {
        var data = new byte[12];
        data[0] = enabled ? (byte)0x02 : (byte)0x03;
        if (!enabled) BitConverter.GetBytes(utcNow.ToFileTimeUtc()).CopyTo(data, 4);
        return data;
    }

    internal static string? ExtractExecutable(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        command = Environment.ExpandEnvironmentVariables(command.Trim());
        if (command.StartsWith('"'))
        {
            var end = command.IndexOf('"', 1);
            return end > 1 ? command[1..end] : command.Trim('"');
        }
        var exeIdx = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0) return command[..(exeIdx + 4)];
        var space = command.IndexOf(' ');
        return space > 0 ? command[..space] : command;
    }

    private static string? GetPublisher(string? exe)
    {
        try
        {
            if (exe is null || !File.Exists(exe)) return null;
            var info = FileVersionInfo.GetVersionInfo(exe);
            return string.IsNullOrWhiteSpace(info.CompanyName) ? null : info.CompanyName.Trim();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Rough estimate (Task Manager's measured impact isn't available to apps).</summary>
    internal static StartupImpact EstimateImpact(string name, string? exe)
    {
        var hay = (name + " " + exe).ToLowerInvariant();
        if (HeavyHints.Any(h => hay.Contains(h))) return StartupImpact.High;
        try
        {
            if (exe is not null && File.Exists(exe))
            {
                var size = new FileInfo(exe).Length;
                if (size > 40 * ByteSize.MB) return StartupImpact.High;
                if (size > 4 * ByteSize.MB) return StartupImpact.Medium;
                return StartupImpact.Low;
            }
        }
        catch
        {
            // ignored
        }
        return StartupImpact.Unknown;
    }
}

public interface IAutoStartService
{
    bool IsEnabled { get; }
    void SetEnabled(bool enabled);
}

/// <summary>Registers SpaceGuard itself in HKCU\...\Run (starts minimized to the tray).</summary>
public sealed class AutoStartService : IAutoStartService
{
    private const string ValueName = "SpaceGuard";

    public bool IsEnabled
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            return key?.GetValue(ValueName) is string;
        }
    }

    public void SetEnabled(bool enabled)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
        if (enabled && Environment.ProcessPath is { } exe) key.SetValue(ValueName, $"\"{exe}\" --minimized");
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
