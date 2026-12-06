namespace SpaceGuard.Core.Models;

public enum ScanMode
{
    Custom,
    Quick,
    Deep,
}

public sealed record ScanOptions
{
    /// <summary>Drive roots to scan, e.g. "C:\", "D:\".</summary>
    public required IReadOnlyList<string> Drives { get; init; }
    /// <summary>Category ids to include. Empty = all.</summary>
    public IReadOnlyCollection<string> CategoryIds { get; init; } = Array.Empty<string>();
    public ScanMode Mode { get; init; } = ScanMode.Custom;
}

public sealed class CategoryScanResult
{
    public required CategoryInfo Category { get; init; }
    public List<ScanItem> Items { get; init; } = new();
    /// <summary>Folders whose empty subfolders should be pruned after cleaning (never the folder itself).</summary>
    public List<string> PruneRoots { get; init; } = new();
    public int InaccessibleCount { get; set; }
    public int ProtectedSkipped { get; set; }
    public string? Error { get; set; }
    public string? Note { get; set; }

    public long TotalBytes => Items.Where(i => i.IsActionable).Sum(i => i.Size);
    public int ItemCount => Items.Count;
}

public sealed class ScanResult
{
    public required IReadOnlyList<CategoryScanResult> Categories { get; init; }
    public required IReadOnlyList<string> Drives { get; init; }
    public DateTime CompletedAt { get; init; } = DateTime.Now;
    public TimeSpan Duration { get; init; }
    public ScanMode Mode { get; init; }
    public bool WasCancelled { get; init; }

    public long TotalBytes => Categories.Sum(c => c.TotalBytes);
    public int TotalItems => Categories.Sum(c => c.ItemCount);
}

public sealed record ScanProgress(
    double Percent,
    string? CurrentCategory,
    string? CurrentPath,
    long FilesFound,
    long BytesFound,
    int CategoriesCompleted,
    int CategoriesTotal);
