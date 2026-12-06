namespace SpaceGuard.Core.Models;

public sealed record FolderSizeNode(
    string Name,
    string Path,
    long Size,
    int FileCount,
    bool IsDirectory,
    DateTime LastModifiedUtc,
    bool IsProtected);
