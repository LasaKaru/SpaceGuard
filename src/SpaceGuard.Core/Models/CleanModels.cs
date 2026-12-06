namespace SpaceGuard.Core.Models;

public enum DeleteMode
{
    /// <summary>Delete permanently (default for caches and temporary files).</summary>
    Permanent,
    /// <summary>Send to the Windows Recycle Bin (default for user files: duplicates, large files).</summary>
    RecycleBin,
    /// <summary>Move to a review folder instead of deleting.</summary>
    MoveToFolder,
}

public sealed record CleanOptions
{
    public DeleteMode Mode { get; init; } = DeleteMode.Permanent;
    public string? MoveDestination { get; init; }
    /// <summary>Simulate: report what would be removed, touch nothing.</summary>
    public bool DryRun { get; init; }
    public IReadOnlyCollection<string> PruneRoots { get; init; } = Array.Empty<string>();
}

public enum ItemStatus
{
    Removed,
    Simulated,
    Skipped,
    Failed,
}

public sealed record ItemOutcome(ScanItem Item, ItemStatus Status, long FreedBytes, string? Message = null);

public sealed record CleanProgress(double Percent, int Processed, int Total, long FreedBytes, string? CurrentPath);

public sealed class CleanResult
{
    public required IReadOnlyList<ItemOutcome> Outcomes { get; init; }
    public TimeSpan Duration { get; init; }
    public bool DryRun { get; init; }
    public bool WasCancelled { get; init; }

    public long FreedBytes => Outcomes.Sum(o => o.FreedBytes);
    public int RemovedCount => Outcomes.Count(o => o.Status is ItemStatus.Removed or ItemStatus.Simulated);
    public int FailedCount => Outcomes.Count(o => o.Status == ItemStatus.Failed);
    public int SkippedCount => Outcomes.Count(o => o.Status == ItemStatus.Skipped);
}
