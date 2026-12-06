namespace SpaceGuard.Core.Models;

/// <summary>Free space of one drive at one point in time (one per drive per day is kept).</summary>
public sealed record SpaceSnapshot(DateTime Date, string Drive, long FreeBytes, long TotalBytes);

/// <summary>Trend of a drive's free space and a simple linear forecast.</summary>
public sealed record SpaceForecast(
    string Drive,
    IReadOnlyList<SpaceSnapshot> Points,
    /// <summary>Average change of free space per day (negative = filling up).</summary>
    double BytesPerDay,
    /// <summary>Days until the drive is full at the current rate, or null when free space isn't shrinking.</summary>
    int? DaysUntilFull,
    /// <summary>Change of free space over the covered period (negative = less free space).</summary>
    long Change,
    int DaysCovered);

public enum InsightSeverity
{
    Info,
    Suggestion,
    Warning,
}

/// <summary>What happens when the user clicks an insight's action button.</summary>
public enum InsightAction
{
    None,
    QuickScan,
    DeepScan,
    OpenSmartClean,
    OpenLargeFiles,
    OpenDuplicates,
    OpenApps,
    OpenOptimize,
    OpenSafety,
    OpenSettings,
    OpenFolder,
}

public sealed record Insight
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Message { get; init; }
    public InsightSeverity Severity { get; init; } = InsightSeverity.Suggestion;
    public string Icon { get; init; } = "Info";
    public InsightAction Action { get; init; } = InsightAction.None;
    public string? ActionText { get; init; }
    /// <summary>Folder to open for <see cref="InsightAction.OpenFolder"/>.</summary>
    public string? Target { get; init; }
    /// <summary>Space involved, for sorting and display (0 when not applicable).</summary>
    public long Bytes { get; init; }
}

/// <summary>Cheap facts about the machine the insights are derived from.</summary>
public sealed record InsightFacts
{
    public DriveModel? SystemDrive { get; init; }
    public long RecycleBinBytes { get; init; }
    public long HibernationBytes { get; init; }
    public bool WindowsOldExists { get; init; }
    public string? DownloadsPath { get; init; }
    public long OldDownloadsBytes { get; init; }
    public int OldDownloadsCount { get; init; }
    public int EnabledStartupCount { get; init; }
    public SpaceForecast? Forecast { get; init; }
}
