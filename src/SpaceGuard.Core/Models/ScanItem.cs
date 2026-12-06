namespace SpaceGuard.Core.Models;

public enum ItemActionKind
{
    /// <summary>Delete a single file.</summary>
    DeleteFile,
    /// <summary>Delete a directory tree file-by-file (protected children are preserved).</summary>
    DeleteDirectory,
    /// <summary>Permanently remove an entry from the Recycle Bin ($R + $I pair).</summary>
    RecycleBinEntry,
    /// <summary>Remove an old driver package via pnputil (refuses drivers in use).</summary>
    DriverPackage,
    /// <summary>Turn hibernation off (removes hiberfil.sys).</summary>
    DisableHibernation,
    /// <summary>Delete all but the most recent system restore point.</summary>
    DeleteOldRestorePoints,
    /// <summary>Informational only – cannot be cleaned by SpaceGuard.</summary>
    InfoOnly,
}

/// <summary>A single thing found by a scan that could be cleaned.</summary>
public sealed class ScanItem
{
    public required string Path { get; init; }
    public required string CategoryId { get; init; }
    public long Size { get; init; }
    public DateTime LastModifiedUtc { get; init; }
    public ItemActionKind Action { get; init; } = ItemActionKind.DeleteFile;
    /// <summary>Friendly name (e.g. original path of a recycled file). Defaults to the file name.</summary>
    public string? DisplayName { get; init; }
    /// <summary>Optional secondary text (driver version, note, ...).</summary>
    public string? Detail { get; init; }
    /// <summary>Extra argument for special actions (oemNN.inf, drive root, ...).</summary>
    public string? ActionArgument { get; init; }
    /// <summary>Companion paths removed with the item (e.g. the $I metadata file of a recycled item).</summary>
    public IReadOnlyList<string> CompanionPaths { get; init; } = Array.Empty<string>();
    /// <summary>Size is an estimate (restore points).</summary>
    public bool IsEstimate { get; init; }
    public int FileCount { get; init; } = 1;

    public bool IsActionable => Action != ItemActionKind.InfoOnly;
    public string Name => DisplayName ?? Utilities.PathUtil.GetFileName(Path);
}
