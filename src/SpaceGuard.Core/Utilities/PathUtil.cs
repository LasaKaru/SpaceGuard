namespace SpaceGuard.Core.Utilities;

/// <summary>
/// Path helpers that behave identically regardless of the OS the code runs on, so protection
/// rules (which are written with Windows paths) are deterministic and unit-testable.
/// All comparisons are case-insensitive, like NTFS.
/// </summary>
public static class PathUtil
{
    public static readonly StringComparison Comparison = StringComparison.OrdinalIgnoreCase;
    public static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;
    private static readonly char[] Separators = { '\\', '/' };

    /// <summary>Expands environment variables, resolves '.' / '..' and trims trailing separators (except for roots).</summary>
    public static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));

        if (IsWindowsStyle(path)) return NormalizeWindows(path);

        try { path = Path.GetFullPath(path); } catch { /* keep as-is */ }
        return path.Length > 1 ? path.TrimEnd(Separators) : path;
    }

    public static bool IsWindowsStyle(string path) =>
        (path.Length >= 2 && char.IsLetter(path[0]) && path[1] == ':') || path.StartsWith(@"\\", StringComparison.Ordinal);

    private static string NormalizeWindows(string path)
    {
        path = path.Replace('/', '\\');
        var isUnc = path.StartsWith(@"\\", StringComparison.Ordinal);
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            path = path[4..];
            isUnc = path.StartsWith("UNC\\", StringComparison.OrdinalIgnoreCase);
            if (isUnc) path = @"\\" + path[4..];
        }

        var parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var stack = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            if (part == ".") continue;
            if (part == "..")
            {
                if (stack.Count > 1) stack.RemoveAt(stack.Count - 1);
                continue;
            }
            stack.Add(part);
        }

        if (stack.Count == 0) return isUnc ? @"\\" : string.Empty;
        if (!isUnc && stack[0].Length == 2 && stack[0][1] == ':')
            stack[0] = char.ToUpperInvariant(stack[0][0]) + ":";

        var result = string.Join('\\', stack);
        if (isUnc) return @"\\" + result;
        return stack.Count == 1 ? result + "\\" : result;
    }

    /// <summary>True when <paramref name="path"/> equals <paramref name="root"/> or lives underneath it. Both should be normalized.</summary>
    public static bool IsSameOrUnder(string path, string root)
    {
        if (root.Length == 0 || path.Length < root.Length) return false;
        if (path.Equals(root, Comparison)) return true;
        if (!path.StartsWith(root, Comparison)) return false;
        var last = root[^1];
        if (last is '\\' or '/') return true;
        var next = path[root.Length];
        return next is '\\' or '/';
    }

    public static string[] Segments(string path) => path.Split(Separators, StringSplitOptions.RemoveEmptyEntries);

    public static string GetFileName(string path)
    {
        var trimmed = path.TrimEnd(Separators);
        var idx = trimmed.LastIndexOfAny(Separators);
        return idx < 0 ? trimmed : trimmed[(idx + 1)..];
    }

    public static string GetDirectory(string path)
    {
        var trimmed = path.TrimEnd(Separators);
        var idx = trimmed.LastIndexOfAny(Separators);
        if (idx < 0) return string.Empty;
        var dir = trimmed[..idx];
        return dir.Length == 2 && dir[1] == ':' ? dir + "\\" : dir;
    }

    public static string GetExtension(string path)
    {
        var name = GetFileName(path);
        var idx = name.LastIndexOf('.');
        return idx <= 0 ? string.Empty : name[idx..].ToLowerInvariant();
    }

    /// <summary>Drive root ("C:\") of a Windows path, or "/" style root otherwise.</summary>
    public static string GetRoot(string path)
    {
        if (path.Length >= 2 && path[1] == ':') return char.ToUpperInvariant(path[0]) + @":\";
        try { return Path.GetPathRoot(path) ?? string.Empty; } catch { return string.Empty; }
    }

    public static bool IsDriveRoot(string normalizedPath) =>
        (normalizedPath.Length == 3 && normalizedPath[1] == ':' && normalizedPath[2] == '\\') || normalizedPath == "/";

    /// <summary>Shortens a long path for display: "C:\Users\...\cache\file.tmp".</summary>
    public static string Compact(string path, int maxLength = 80)
    {
        if (string.IsNullOrEmpty(path) || path.Length <= maxLength) return path;
        var name = GetFileName(path);
        var root = GetRoot(path);
        var budget = maxLength - name.Length - root.Length - 5;
        if (budget <= 0) return "…" + path[^(maxLength - 1)..];
        var middle = path.Substring(root.Length, Math.Min(budget, path.Length - root.Length));
        return root + middle + "…\\" + name;
    }

    public static string Combine(params string[] parts) => Path.Combine(parts);
}
