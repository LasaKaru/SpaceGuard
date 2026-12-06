using SpaceGuard.Core.Models;

namespace SpaceGuard.ViewModels.Infrastructure;

public enum PageKey
{
    Dashboard,
    SmartClean,
    Duplicates,
    LargeFiles,
    SpaceMap,
    Apps,
    Optimize,
    Safety,
    Settings,
}

public sealed record NavigateMessage(PageKey Page);

/// <summary>Ask the Smart Clean page to start a scan in the given mode.</summary>
public sealed record StartScanMessage(ScanMode Mode);

public sealed record ScanCompletedMessage(ScanResult Result);

public sealed record CleanCompletedMessage(long FreedBytes);

public sealed record ProtectionChangedMessage;
