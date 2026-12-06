using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Scanning;

public static class ScanContextExtensions
{
    /// <summary>True when the drive holding <paramref name="path"/> is part of the scan.</summary>
    public static bool IncludesPath(this ScanContext ctx, string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        var root = PathUtil.GetRoot(PathUtil.Normalize(path));
        return ctx.Drives.Any(d => d.Equals(root, PathUtil.Comparison));
    }
}
