using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Models;

public sealed record DuplicateScanOptions
{
    public required IReadOnlyList<string> Roots { get; init; }
    public long MinimumSize { get; init; } = 1 * ByteSize.MB;
    public long MaximumSize { get; init; }
    public IReadOnlyCollection<FileKind> Kinds { get; init; } = Array.Empty<FileKind>();
    public bool IncludeHidden { get; init; }
}

public sealed record DuplicateFile(string Path, long Size, DateTime LastModifiedUtc, DateTime CreatedUtc);

public sealed class DuplicateGroup
{
    public required string Hash { get; init; }
    public required long FileSize { get; init; }
    public required IReadOnlyList<DuplicateFile> Files { get; init; }
    public long WastedBytes => FileSize * Math.Max(0, Files.Count - 1);
    public FileKind Kind => FileTypeClassifier.Classify(Files[0].Path);
}

public enum DuplicateScanPhase
{
    Enumerating,
    QuickHashing,
    FullHashing,
    Grouping,
}

public sealed record DuplicateScanProgress(
    DuplicateScanPhase Phase,
    double Percent,
    long FilesSeen,
    long Candidates,
    long Hashed,
    string? CurrentPath);
