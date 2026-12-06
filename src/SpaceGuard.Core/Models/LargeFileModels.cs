using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Models;

public sealed record LargeFileOptions
{
    public required IReadOnlyList<string> Roots { get; init; }
    public long MinimumSize { get; init; } = 100 * ByteSize.MB;
    public IReadOnlyCollection<FileKind> Kinds { get; init; } = Array.Empty<FileKind>();
    /// <summary>Only files not modified since this date (null = any).</summary>
    public DateTime? NotModifiedSinceUtc { get; init; }
    public int MaxResults { get; init; } = 500;
    public bool IncludeProtected { get; init; } = true;
}

public sealed record LargeFileItem(string Path, long Size, DateTime LastModifiedUtc, bool IsProtected)
{
    public FileKind Kind => FileTypeClassifier.Classify(Path);
    public string Name => PathUtil.GetFileName(Path);
    public string Folder => PathUtil.GetDirectory(Path);
}

public sealed record FileSearchProgress(long FilesSeen, long Matches, string? CurrentPath);
