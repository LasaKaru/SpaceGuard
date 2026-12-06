namespace SpaceGuard.Core.Models;

public enum RegHive
{
    CurrentUser,
    LocalMachine,
}

public enum RegistryIssueKind
{
    MissingSharedDll,
    ObsoleteSoftware,
    InvalidAppPath,
    BrokenStartupEntry,
    MuiCache,
    MissingInstallerFolder,
    MissingHelpFile,
    AppLeftover,
}

/// <summary>One registry key or value that points at something that no longer exists.</summary>
public sealed record RegistryIssue
{
    public required RegistryIssueKind Kind { get; init; }
    public required RegHive Hive { get; init; }
    public required string KeyPath { get; init; }
    /// <summary>Null means the whole key is removed; otherwise only this value ("" = default value).</summary>
    public string? ValueName { get; init; }
    public required string Title { get; init; }
    public string? Detail { get; init; }
    /// <summary>The file or folder the entry refers to that is missing (re-checked right before fixing).</summary>
    public string? MissingPath { get; init; }

    public bool IsWholeKey => ValueName is null;
    public bool RequiresAdmin => Hive == RegHive.LocalMachine;
    public string HiveName => Hive == RegHive.LocalMachine ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER";
    public string FullKey => $"{HiveName}\\{KeyPath}";
    /// <summary>Stable identity, used for the ignore list.</summary>
    public string Id => ValueName is null ? FullKey : $"{FullKey}|{ValueName}";
}

public sealed record RegistryFixResult(int Fixed, int Skipped, int Failed, string? BackupPath, bool DryRun, IReadOnlyList<string> Messages)
{
    /// <summary><see cref="RegistryIssue.Id"/> of every entry that couldn't be removed.</summary>
    public IReadOnlyList<string> FailedIds { get; init; } = Array.Empty<string>();
}

public sealed record RegistryBackup(string Path, DateTime Created, int Entries, long Bytes)
{
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
}
