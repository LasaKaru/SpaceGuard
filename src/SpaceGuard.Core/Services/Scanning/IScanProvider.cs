using SpaceGuard.Core.Models;

namespace SpaceGuard.Core.Services.Scanning;

/// <summary>A scan category implementation. Providers never delete anything.</summary>
public interface IScanProvider
{
    CategoryInfo Info { get; }

    /// <summary>Whether this provider has anything to do for the selected drives / settings.</summary>
    bool AppliesTo(ScanContext context);

    Task<CategoryScanResult> ScanAsync(ScanContext context, CancellationToken ct);
}
