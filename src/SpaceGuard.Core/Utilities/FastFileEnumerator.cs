using System.IO.Enumeration;

namespace SpaceGuard.Core.Utilities;

/// <summary>Lightweight file entry captured during enumeration (no extra file system calls, no handles kept open).</summary>
public readonly record struct FileEntry(string Path, long Length, DateTime LastWriteTimeUtc, FileAttributes Attributes)
{
    public bool IsHidden => (Attributes & FileAttributes.Hidden) != 0;
    public bool IsSystem => (Attributes & FileAttributes.System) != 0;
}

/// <summary>
/// Fast, allocation-light recursive enumeration built on <see cref="FileSystemEnumerable{TResult}"/>.
/// Files are never opened (so nothing gets locked), inaccessible folders are skipped,
/// reparse points (junctions / symlinks) are never followed, and directories rejected by
/// <paramref name="shouldRecurse"/> (e.g. protected developer folders) are pruned entirely.
/// </summary>
public static class FastFileEnumerator
{
    private static EnumerationOptions Options(bool recurse) => new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = recurse,
        ReturnSpecialDirectories = false,
        AttributesToSkip = 0,
        BufferSize = 64 * 1024,
    };

    public static IEnumerable<FileEntry> EnumerateFiles(
        string root,
        bool recurse = true,
        Func<string, bool>? shouldRecurse = null,
        string? searchPattern = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) yield break;

        IEnumerator<FileEntry>? enumerator = null;
        try
        {
            var enumerable = new FileSystemEnumerable<FileEntry>(
                root,
                (ref FileSystemEntry e) => new FileEntry(e.ToFullPath(), e.Length, e.LastWriteTimeUtc.UtcDateTime, e.Attributes),
                Options(recurse))
            {
                ShouldIncludePredicate = (ref FileSystemEntry e) =>
                {
                    ct.ThrowIfCancellationRequested();
                    if (e.IsDirectory) return false;
                    return searchPattern is null || FileSystemName.MatchesSimpleExpression(searchPattern, e.FileName, ignoreCase: true);
                },
                ShouldRecursePredicate = (ref FileSystemEntry e) =>
                {
                    ct.ThrowIfCancellationRequested();
                    if ((e.Attributes & FileAttributes.ReparsePoint) != 0) return false;
                    return shouldRecurse is null || shouldRecurse(e.ToFullPath());
                },
            };
            enumerator = enumerable.GetEnumerator();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            yield break;
        }

        using (enumerator)
        {
            while (true)
            {
                FileEntry current;
                try
                {
                    if (!enumerator.MoveNext()) yield break;
                    current = enumerator.Current;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    yield break;
                }
                yield return current;
            }
        }
    }

    /// <summary>Enumerates immediate subdirectories (no reparse points), swallowing access errors.</summary>
    public static IEnumerable<FileEntry> EnumerateDirectories(string root, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return Array.Empty<FileEntry>();
        try
        {
            var enumerable = new FileSystemEnumerable<FileEntry>(
                root,
                (ref FileSystemEntry e) => new FileEntry(e.ToFullPath(), 0, e.LastWriteTimeUtc.UtcDateTime, e.Attributes),
                Options(false))
            {
                ShouldIncludePredicate = (ref FileSystemEntry e) =>
                {
                    ct.ThrowIfCancellationRequested();
                    return e.IsDirectory && (e.Attributes & FileAttributes.ReparsePoint) == 0;
                },
            };
            return enumerable.ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return Array.Empty<FileEntry>();
        }
    }

    /// <summary>Total size and file count of a directory tree.</summary>
    public static (long Bytes, int Files, DateTime LastWriteUtc) Measure(string root, Func<string, bool>? shouldRecurse = null, CancellationToken ct = default)
    {
        long bytes = 0;
        var files = 0;
        var last = DateTime.MinValue;
        foreach (var f in EnumerateFiles(root, true, shouldRecurse, null, ct))
        {
            bytes += f.Length;
            files++;
            if (f.LastWriteTimeUtc > last) last = f.LastWriteTimeUtc;
        }
        return (bytes, files, last);
    }
}
