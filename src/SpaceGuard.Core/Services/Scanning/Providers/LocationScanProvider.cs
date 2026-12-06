using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Scanning.Providers;

/// <summary>A folder (optionally filtered) that a category collects files from.</summary>
public sealed record ScanLocation(
    string Root,
    bool Recurse = true,
    string? Pattern = null,
    TimeSpan? MinAge = null,
    bool PruneEmptyFolders = false);

/// <summary>Base class for categories that simply collect files from known locations.</summary>
public abstract class LocationScanProvider : IScanProvider
{
    public abstract CategoryInfo Info { get; }

    protected abstract IEnumerable<ScanLocation> GetLocations(ScanContext ctx);

    public virtual bool AppliesTo(ScanContext ctx) =>
        GetLocations(ctx).Any(l => ctx.IncludesPath(l.Root) && Directory.Exists(l.Root));

    public virtual Task<CategoryScanResult> ScanAsync(ScanContext ctx, CancellationToken ct)
    {
        var result = new CategoryScanResult { Category = Info };
        var seen = new HashSet<string>(PathUtil.Comparer);
        var locations = GetLocations(ctx)
            .Where(l => !string.IsNullOrWhiteSpace(l.Root) && ctx.IncludesPath(l.Root))
            .DistinctBy(l => PathUtil.Normalize(l.Root) + "|" + l.Pattern, PathUtil.Comparer);

        foreach (var location in locations)
        {
            ct.ThrowIfCancellationRequested();
            CollectFiles(ctx, location, result, seen, ct);
        }

        Finish(ctx, result);
        return Task.FromResult(result);
    }

    protected virtual void Finish(ScanContext ctx, CategoryScanResult result) { }

    protected static void CollectFiles(ScanContext ctx, ScanLocation location, CategoryScanResult result, HashSet<string> seen, CancellationToken ct)
    {
        if (!Directory.Exists(location.Root)) return;
        ctx.ReportVisiting(location.Root);
        var cutoff = location.MinAge is { } age ? ctx.NowUtc - age : DateTime.MaxValue;

        foreach (var file in FastFileEnumerator.EnumerateFiles(location.Root, location.Recurse, ctx.Protection.ShouldRecurse, location.Pattern, ct))
        {
            if (file.LastWriteTimeUtc > cutoff) continue;
            if (!seen.Add(file.Path)) continue;
            if (ctx.Protection.Check(file.Path).IsProtected)
            {
                result.ProtectedSkipped++;
                continue;
            }

            result.Items.Add(new ScanItem
            {
                Path = file.Path,
                CategoryId = result.Category.Id,
                Size = file.Length,
                LastModifiedUtc = file.LastWriteTimeUtc,
                Action = ItemActionKind.DeleteFile,
            });
            ctx.ReportFound(file.Path, file.Length);
        }

        if (location.PruneEmptyFolders && !result.PruneRoots.Contains(location.Root, PathUtil.Comparer))
            result.PruneRoots.Add(location.Root);
    }

    protected static string Win(params string[] parts) => Path.Combine(new[] { KnownPaths.Windows }.Concat(parts).ToArray());
    protected static string Local(params string[] parts) => Path.Combine(new[] { KnownPaths.LocalAppData }.Concat(parts).ToArray());
    protected static string ProgData(params string[] parts) => Path.Combine(new[] { KnownPaths.ProgramData }.Concat(parts).ToArray());
}
