namespace SpaceGuard.Core.Models;

/// <summary>How careful the user should be with a category. Drives default selection and warnings.</summary>
public enum RiskLevel
{
    /// <summary>Caches and leftovers that Windows or the app recreates. Selected by default.</summary>
    Safe,
    /// <summary>Usually fine, but worth a glance (e.g. Recycle Bin, residual folders). Not selected by default.</summary>
    Review,
    /// <summary>System-level changes with side effects (Windows.old, restore points, hibernation). Requires acknowledgement.</summary>
    Advanced,
}

public enum CategoryGroup
{
    System,
    Browsers,
    User,
    Advanced,
    /// <summary>Caches of desktop apps (Teams, Discord, VS Code…).</summary>
    Apps,
    /// <summary>Opt-in browser traces: history, cookies, sessions.</summary>
    Privacy,
}

/// <summary>Static description of a scan category.</summary>
public sealed record CategoryInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public CategoryGroup Group { get; init; } = CategoryGroup.System;
    public RiskLevel Risk { get; init; } = RiskLevel.Safe;
    public bool SelectedByDefault { get; init; } = true;
    public bool RequiresAdmin { get; init; }
    /// <summary>Icon key resolved by the UI (e.g. "Temp", "Browser").</summary>
    public string Icon { get; init; } = "File";
    /// <summary>Extra warning shown on the card and in the confirmation dialog.</summary>
    public string? Warning { get; init; }
    /// <summary>Included in the "Quick Safe Scan".</summary>
    public bool IncludedInQuickScan { get; init; } = true;
    /// <summary>Scans every selected drive (not only the system drive).</summary>
    public bool IsPerDrive { get; init; }
    public int Order { get; init; }
}
