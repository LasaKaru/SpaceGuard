using System.Text.RegularExpressions;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Scanning.Providers;

/// <summary>Windows.old and upgrade staging folders ($WINDOWS.~BT, $Windows.~WS, ...).</summary>
public sealed class OldWindowsProvider : IScanProvider
{
    private static readonly string[] SetupFolders = { "$WINDOWS.~BT", "$Windows.~WS", "$GetCurrent", "$SysReset" };

    public CategoryInfo Info { get; } = new()
    {
        Id = "windows-old",
        Name = "Previous Windows installation",
        Description = "Windows.old and upgrade staging folders left after a feature update.",
        Group = CategoryGroup.Advanced,
        Icon = "History",
        Risk = RiskLevel.Advanced,
        SelectedByDefault = false,
        RequiresAdmin = true,
        IncludedInQuickScan = false,
        IsPerDrive = true,
        Warning = "After removing Windows.old you can no longer roll back to your previous version of Windows.",
        Order = 200,
    };

    public bool AppliesTo(ScanContext ctx) => Candidates(ctx).Any(Directory.Exists);

    private static IEnumerable<string> Candidates(ScanContext ctx)
    {
        foreach (var drive in ctx.Drives)
        {
            if (drive.Equals(ctx.SystemDriveRoot, PathUtil.Comparison))
                yield return Path.Combine(drive, "Windows.old");
            foreach (var f in SetupFolders) yield return Path.Combine(drive, f);
        }
    }

    public Task<CategoryScanResult> ScanAsync(ScanContext ctx, CancellationToken ct)
    {
        var result = new CategoryScanResult { Category = Info };
        foreach (var dir in Candidates(ctx).Where(Directory.Exists))
        {
            ct.ThrowIfCancellationRequested();
            ctx.ReportVisiting(dir);
            var (bytes, files, last) = FastFileEnumerator.Measure(dir, null, ct);
            result.Items.Add(new ScanItem
            {
                Path = dir,
                CategoryId = Info.Id,
                Size = bytes,
                FileCount = files,
                LastModifiedUtc = last,
                Action = ItemActionKind.DeleteDirectory,
                Detail = $"{files:N0} files",
            });
            ctx.ReportFound(dir, bytes);
        }

        if (!ctx.IsElevated && result.Items.Count > 0)
            result.Note = "Run SpaceGuard as administrator to remove these folders. Windows Disk Cleanup can also remove them.";
        return Task.FromResult(result);
    }
}

/// <summary>FOUND.000 folders created by CHKDSK containing recovered file fragments.</summary>
public sealed class ChkdskFragmentsProvider : IScanProvider
{
    private static readonly Regex FoundFolder = new(@"^found\.\d{3}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public CategoryInfo Info { get; } = new()
    {
        Id = "chkdsk-fragments",
        Name = "Disk check fragments",
        Description = "Recovered file fragments (FOUND.000 folders) created by CHKDSK. Practically never useful.",
        Icon = "Disk",
        IsPerDrive = true,
        Order = 65,
    };

    public bool AppliesTo(ScanContext ctx) => true;

    public Task<CategoryScanResult> ScanAsync(ScanContext ctx, CancellationToken ct)
    {
        var result = new CategoryScanResult { Category = Info };
        foreach (var drive in ctx.Drives)
        {
            foreach (var dir in FastFileEnumerator.EnumerateDirectories(drive, ct))
            {
                if (!FoundFolder.IsMatch(PathUtil.GetFileName(dir.Path))) continue;
                var (bytes, files, last) = FastFileEnumerator.Measure(dir.Path, null, ct);
                result.Items.Add(new ScanItem
                {
                    Path = dir.Path,
                    CategoryId = Info.Id,
                    Size = bytes,
                    FileCount = files,
                    LastModifiedUtc = last,
                    Action = ItemActionKind.DeleteDirectory,
                    Detail = $"{files:N0} fragments",
                });
                ctx.ReportFound(dir.Path, bytes);
            }
        }
        return Task.FromResult(result);
    }
}

/// <summary>Empty folder trees in temp and AppData. Hidden/system folders and recent folders are left alone.</summary>
public sealed class EmptyFoldersProvider : IScanProvider
{
    private const int MaxDepth = 16;
    private static readonly HashSet<string> SkipTopLevel = new(StringComparer.OrdinalIgnoreCase)
    {
        "Packages", "Microsoft", "Programs", "ConnectedDevicesPlatform", "Comms", "PlaceholderTileLogoFolder", "Publishers", "VirtualStore",
    };

    public CategoryInfo Info { get; } = new()
    {
        Id = "empty-folders",
        Name = "Empty folders",
        Description = "Folders in Temp and AppData that contain nothing at all. They take almost no space but add clutter.",
        Group = CategoryGroup.User,
        Icon = "Folder",
        Risk = RiskLevel.Review,
        SelectedByDefault = false,
        IncludedInQuickScan = false,
        Order = 150,
    };

    public bool AppliesTo(ScanContext ctx) => ctx.IncludesPath(KnownPaths.LocalAppData);

    public Task<CategoryScanResult> ScanAsync(ScanContext ctx, CancellationToken ct)
    {
        var result = new CategoryScanResult { Category = Info, Note = "Removing empty folders frees very little space; it is purely tidying." };
        var cutoff = ctx.NowUtc - TimeSpan.FromDays(7);
        var roots = new[] { KnownPaths.UserTemp, KnownPaths.LocalAppData, KnownPaths.RoamingAppData }
            .Select(PathUtil.Normalize).Distinct(PathUtil.Comparer);

        foreach (var root in roots)
        {
            foreach (var child in FastFileEnumerator.EnumerateDirectories(root, ct))
            {
                if (SkipTopLevel.Contains(PathUtil.GetFileName(child.Path))) continue;
                var found = new List<string>();
                if (Visit(ctx, child, 0, cutoff, found, ct)) found.Add(child.Path);
                foreach (var dir in found)
                {
                    if (ctx.Protection.Check(dir, isDirectory: true).IsProtected) { result.ProtectedSkipped++; continue; }
                    result.Items.Add(new ScanItem { Path = dir, CategoryId = Info.Id, Action = ItemActionKind.DeleteDirectory, FileCount = 0 });
                    ctx.ReportFound(dir, 0);
                }
            }
        }
        return Task.FromResult(result);
    }

    /// <summary>Returns true when <paramref name="dir"/> is (recursively) empty. Collects top-most empty children otherwise.</summary>
    private static bool Visit(ScanContext ctx, FileEntry dir, int depth, DateTime cutoff, List<string> found, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if ((dir.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) return false;
        if (depth > MaxDepth || !ctx.Protection.ShouldRecurse(dir.Path)) return false;

        bool hasFiles;
        try { hasFiles = Directory.EnumerateFiles(dir.Path).Any(); }
        catch { return false; }

        var emptyChildren = new List<string>();
        var allChildrenEmpty = true;
        foreach (var sub in FastFileEnumerator.EnumerateDirectories(dir.Path, ct))
        {
            if (Visit(ctx, sub, depth + 1, cutoff, found, ct)) emptyChildren.Add(sub.Path);
            else allChildrenEmpty = false;
        }

        var empty = !hasFiles && allChildrenEmpty && dir.LastWriteTimeUtc < cutoff;
        if (!empty) found.AddRange(emptyChildren);
        return empty;
    }
}
