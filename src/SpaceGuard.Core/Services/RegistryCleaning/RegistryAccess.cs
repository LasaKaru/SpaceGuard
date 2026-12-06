using Microsoft.Win32;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.RegistryCleaning;

/// <summary>The registry operations SpaceGuard needs. Abstracted so scanning logic can be tested without Windows.</summary>
public interface IRegistryAccess
{
    bool KeyExists(RegHive hive, string path);
    IReadOnlyList<string> GetSubKeyNames(RegHive hive, string path);
    IReadOnlyList<string> GetValueNames(RegHive hive, string path);
    object? GetValue(RegHive hive, string path, string name);
    RegistryValueKind GetValueKind(RegHive hive, string path, string name);
    void DeleteKeyTree(RegHive hive, string path);
    void DeleteValue(RegHive hive, string path, string name);
}

/// <summary>Real registry. HKLM is opened in the 64-bit view; 32-bit entries are reached via WOW6432Node paths.</summary>
public sealed class WindowsRegistryAccess : IRegistryAccess
{
    private static RegistryKey Base(RegHive hive) => hive == RegHive.LocalMachine
        ? RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
        : RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);

    private static RegistryKey? Open(RegHive hive, string path, bool writable = false)
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var root = Base(hive);
        return root.OpenSubKey(path, writable);
    }

    public bool KeyExists(RegHive hive, string path)
    {
        using var key = Open(hive, path);
        return key is not null;
    }

    public IReadOnlyList<string> GetSubKeyNames(RegHive hive, string path)
    {
        try
        {
            using var key = Open(hive, path);
            return key?.GetSubKeyNames() ?? Array.Empty<string>();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return Array.Empty<string>();
        }
    }

    public IReadOnlyList<string> GetValueNames(RegHive hive, string path)
    {
        try
        {
            using var key = Open(hive, path);
            return key?.GetValueNames() ?? Array.Empty<string>();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return Array.Empty<string>();
        }
    }

    public object? GetValue(RegHive hive, string path, string name)
    {
        try
        {
            using var key = Open(hive, path);
            return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return null;
        }
    }

    public RegistryValueKind GetValueKind(RegHive hive, string path, string name)
    {
        try
        {
            using var key = Open(hive, path);
            return key?.GetValueKind(name) ?? RegistryValueKind.Unknown;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return RegistryValueKind.Unknown;
        }
    }

    public void DeleteKeyTree(RegHive hive, string path)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var root = Base(hive);
        root.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
    }

    public void DeleteValue(RegHive hive, string path, string name)
    {
        using var key = Open(hive, path, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}

/// <summary>File-system checks used to decide whether a registry entry points at something missing.</summary>
public interface IPathProbe
{
    bool Exists(string path);
    /// <summary>False when the drive (e.g. an unplugged USB disk) isn't available: entries there are never "missing".</summary>
    bool IsDriveAvailable(string root);
}

public sealed class FileSystemPathProbe : IPathProbe
{
    public bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    public bool IsDriveAvailable(string root)
    {
        try
        {
            var drive = new DriveInfo(root);
            return drive.IsReady && drive.DriveType is DriveType.Fixed or DriveType.Ram;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

public static class RegistryPaths
{
    /// <summary>
    /// True only when <paramref name="raw"/> is an absolute local path on an available fixed drive that doesn't exist.
    /// Anything uncertain (relative names, unresolved variables, network or removable drives) counts as "not missing".
    /// </summary>
    public static bool IsMissing(string? raw, IPathProbe probe)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var path = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"')).Trim();
        if (path.Contains('%') || path.IndexOfAny(new[] { '*', '?', '<', '>', '|' }) >= 0) return false;
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path[4..];
        if (CommandLine.IsUncPath(path) || !CommandLine.IsAbsoluteWindowsPath(path)) return false;
        if (!probe.IsDriveAvailable(path[..3])) return false;
        return !probe.Exists(path.TrimEnd('\\'));
    }

    /// <summary>The executable a command refers to, or null if it can't be verified (bare names resolved via PATH, etc.).</summary>
    public static string? ExecutableOf(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var (file, _) = CommandLine.Split(command);
        return CommandLine.IsAbsoluteWindowsPath(file.Trim()) ? file.Trim() : null;
    }
}
