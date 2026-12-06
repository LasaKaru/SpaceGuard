namespace SpaceGuard.Core.Models;

public enum AppScope
{
    Machine,
    User,
}

/// <summary>A program registered under the Windows "Uninstall" keys.</summary>
public sealed record InstalledApp
{
    /// <summary>Registry key that identifies the entry (unique per scope and view).</summary>
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Publisher { get; init; }
    public string? Version { get; init; }
    public DateTime? InstallDate { get; init; }
    /// <summary>Size reported by the installer (EstimatedSize), 0 when unknown.</summary>
    public long ReportedBytes { get; init; }
    public string? InstallLocation { get; init; }
    public string? UninstallCommand { get; init; }
    public string? IconPath { get; init; }
    public AppScope Scope { get; init; }
    public bool Is32Bit { get; init; }
    public bool CanUninstall => !string.IsNullOrWhiteSpace(UninstallCommand);
}
