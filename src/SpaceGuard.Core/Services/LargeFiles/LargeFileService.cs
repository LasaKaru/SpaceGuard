using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Protection;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.LargeFiles;

public interface ILargeFileService
{
    Task<IReadOnlyList<LargeFileItem>> FindAsync(LargeFileOptions options, IProgress<FileSearchProgress>? progress, CancellationToken ct);
}

/// <summary>Keeps only the top-N largest files in a min-heap, so memory stays flat on huge drives.</summary>
public sealed class LargeFileService : ILargeFileService
{
    private readonly IProtectionService _protection;

    public LargeFileService(IProtectionService protection) => _protection = protection;

    public Task<IReadOnlyList<LargeFileItem>> FindAsync(LargeFileOptions options, IProgress<FileSearchProgress>? progress, CancellationToken ct) =>
        Task.Run<IReadOnlyList<LargeFileItem>>(() =>
        {
            var heap = new PriorityQueue<FileEntry, long>();
            var throttle = new ProgressThrottle(TimeSpan.FromMilliseconds(100));
            var kinds = options.Kinds.Count > 0 ? options.Kinds.ToHashSet() : null;
            var max = Math.Max(1, options.MaxResults);
            long seen = 0, matches = 0;
            var visited = new HashSet<string>(PathUtil.Comparer);

            // Never descend into system-critical trees; user protection rules only flag results.
            Func<string, bool> recurse = options.IncludeProtected
                ? dir => !_protection.CheckCritical(dir, true).IsSystemCritical
                : _protection.ShouldRecurse;

            foreach (var root in options.Roots.Select(PathUtil.Normalize).Distinct(PathUtil.Comparer))
            {
                foreach (var file in FastFileEnumerator.EnumerateFiles(root, true, recurse, null, ct))
                {
                    seen++;
                    if (throttle.ShouldReport()) progress?.Report(new FileSearchProgress(seen, matches, file.Path));
                    if (file.Length < options.MinimumSize) continue;
                    if (options.NotModifiedSinceUtc is { } since && file.LastWriteTimeUtc > since) continue;
                    if (kinds is not null && !kinds.Contains(FileTypeClassifier.Classify(file.Path))) continue;
                    if (!visited.Add(file.Path)) continue;
                    matches++;

                    if (heap.Count < max) heap.Enqueue(file, file.Length);
                    else if (heap.TryPeek(out _, out var smallest) && file.Length > smallest) heap.EnqueueDequeue(file, file.Length);
                }
            }

            progress?.Report(new FileSearchProgress(seen, matches, null));
            var list = new List<LargeFileItem>(heap.Count);
            while (heap.TryDequeue(out var f, out _))
            {
                var isProtected = _protection.Check(f.Path).IsProtected;
                if (isProtected && !options.IncludeProtected) continue;
                list.Add(new LargeFileItem(f.Path, f.Length, f.LastWriteTimeUtc, isProtected));
            }
            list.Reverse();
            return list;
        }, ct);
}
