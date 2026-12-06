using System.Collections.Concurrent;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Protection;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Analyzer;

public interface ISpaceAnalyzerService
{
    /// <summary>Immediate children of <paramref name="folder"/> with their recursive sizes, largest first.</summary>
    Task<IReadOnlyList<FolderSizeNode>> GetChildrenAsync(string folder, IProgress<string>? progress, CancellationToken ct);
}

/// <summary>Read-only "What's taking space?" analysis. Never modifies anything.</summary>
public sealed class SpaceAnalyzerService : ISpaceAnalyzerService
{
    private readonly IProtectionService _protection;

    public SpaceAnalyzerService(IProtectionService protection) => _protection = protection;

    public Task<IReadOnlyList<FolderSizeNode>> GetChildrenAsync(string folder, IProgress<string>? progress, CancellationToken ct) =>
        Task.Run<IReadOnlyList<FolderSizeNode>>(() =>
        {
            var nodes = new ConcurrentBag<FolderSizeNode>();
            var dirs = FastFileEnumerator.EnumerateDirectories(folder, ct);

            Parallel.ForEach(dirs, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, dir =>
            {
                progress?.Report(dir.Path);
                var (bytes, files, last) = FastFileEnumerator.Measure(dir.Path, null, ct);
                nodes.Add(new FolderSizeNode(PathUtil.GetFileName(dir.Path), dir.Path, bytes, files, true,
                    last == DateTime.MinValue ? dir.LastWriteTimeUtc : last,
                    _protection.Check(dir.Path, isDirectory: true).IsProtected));
            });

            foreach (var file in FastFileEnumerator.EnumerateFiles(folder, recurse: false, ct: ct))
                nodes.Add(new FolderSizeNode(PathUtil.GetFileName(file.Path), file.Path, file.Length, 1, false, file.LastWriteTimeUtc,
                    _protection.Check(file.Path).IsProtected));

            return nodes.OrderByDescending(n => n.Size).ToList();
        }, ct);
}
