using System.Collections.Concurrent;
using System.IO.Hashing;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Protection;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Duplicates;

public interface IDuplicateFinderService
{
    Task<IReadOnlyList<DuplicateGroup>> FindAsync(DuplicateScanOptions options, IProgress<DuplicateScanProgress>? progress, CancellationToken ct);
}

/// <summary>
/// Exact duplicate detection in three passes: group by size → quick hash of head+tail →
/// full XxHash128 of the remaining candidates. Files are opened read-only with full sharing,
/// so nothing is ever locked, and cloud placeholders are skipped (hashing would download them).
/// </summary>
public sealed class DuplicateFinderService : IDuplicateFinderService
{
    private const int QuickChunk = 16 * 1024;
    private const FileAttributes CloudAttributes = (FileAttributes)0x00400000 /* RECALL_ON_DATA_ACCESS */ | (FileAttributes)0x00040000 /* RECALL_ON_OPEN */ | FileAttributes.Offline;

    private readonly IProtectionService _protection;
    private readonly ILogService _log;
    private readonly IFileHashCache? _cache;

    public DuplicateFinderService(IProtectionService protection, ILogService log, IFileHashCache? cache = null)
    {
        _protection = protection;
        _log = log;
        _cache = cache;
    }

    public Task<IReadOnlyList<DuplicateGroup>> FindAsync(DuplicateScanOptions options, IProgress<DuplicateScanProgress>? progress, CancellationToken ct) =>
        Task.Run(() =>
        {
            try
            {
                return FindCore(options, progress, ct);
            }
            finally
            {
                // Keep what was hashed, even after a cancelled scan.
                _cache?.Save();
            }
        }, ct);

    private ulong? CachedQuickHash(FileEntry file)
    {
        if (_cache is not null && _cache.TryGetQuick(file.Path, file.Length, file.LastWriteTimeUtc, out var cached)) return cached;
        var h = QuickHash(file.Path, file.Length);
        if (h is not null) _cache?.SetQuick(file.Path, file.Length, file.LastWriteTimeUtc, h.Value);
        return h;
    }

    private UInt128? CachedFullHash(FileEntry file, CancellationToken ct, Action<int> onRead)
    {
        if (_cache is not null && _cache.TryGetFull(file.Path, file.Length, file.LastWriteTimeUtc, out var cached))
        {
            onRead((int)Math.Min(int.MaxValue, file.Length));
            return cached;
        }
        var h = FullHash(file.Path, ct, onRead);
        if (h is not null) _cache?.SetFull(file.Path, file.Length, file.LastWriteTimeUtc, h.Value);
        return h;
    }

    private IReadOnlyList<DuplicateGroup> FindCore(DuplicateScanOptions options, IProgress<DuplicateScanProgress>? progress, CancellationToken ct)
    {
        var throttle = new ProgressThrottle(TimeSpan.FromMilliseconds(100));
        var bySize = new Dictionary<long, List<FileEntry>>();
        long seen = 0;
        var kinds = options.Kinds.Count > 0 ? options.Kinds.ToHashSet() : null;
        var roots = options.Roots.Select(PathUtil.Normalize).Where(r => r.Length > 0).Distinct(PathUtil.Comparer).ToList();
        var visited = new HashSet<string>(PathUtil.Comparer);

        // Pass 1: enumerate
        foreach (var root in roots)
        {
            foreach (var file in FastFileEnumerator.EnumerateFiles(root, true, _protection.ShouldRecurse, null, ct))
            {
                seen++;
                if (throttle.ShouldReport())
                    progress?.Report(new DuplicateScanProgress(DuplicateScanPhase.Enumerating, 0, seen, 0, 0, file.Path));

                if (file.Length < Math.Max(1, options.MinimumSize)) continue;
                if (options.MaximumSize > 0 && file.Length > options.MaximumSize) continue;
                if (!options.IncludeHidden && (file.IsHidden || file.IsSystem)) continue;
                if ((file.Attributes & CloudAttributes) != 0) continue;
                if (kinds is not null && !kinds.Contains(FileTypeClassifier.Classify(file.Path))) continue;
                if (_protection.Check(file.Path).IsProtected) continue;
                if (!visited.Add(file.Path)) continue; // overlapping roots

                if (!bySize.TryGetValue(file.Length, out var list)) bySize[file.Length] = list = new List<FileEntry>(2);
                list.Add(file);
            }
        }

        var candidates = bySize.Values.Where(l => l.Count > 1).SelectMany(l => l).ToList();
        bySize.Clear();
        _log.Info($"Duplicate scan: {seen} files seen, {candidates.Count} size-matched candidates.");

        // Pass 2: quick hash (first + last 16 KB)
        long hashed = 0;
        var quick = new ConcurrentDictionary<(long, ulong), ConcurrentBag<FileEntry>>();
        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, file =>
        {
            var h = CachedQuickHash(file);
            var done = Interlocked.Increment(ref hashed);
            if (throttle.ShouldReport())
                progress?.Report(new DuplicateScanProgress(DuplicateScanPhase.QuickHashing, done * 40d / Math.Max(1, candidates.Count), seen, candidates.Count, done, file.Path));
            if (h is null) return;
            quick.GetOrAdd((file.Length, h.Value), _ => new ConcurrentBag<FileEntry>()).Add(file);
        });

        var fullCandidates = quick.Values.Where(b => b.Count > 1).SelectMany(b => b).ToList();
        quick.Clear();

        // Pass 3: full hash
        var totalBytes = Math.Max(1, fullCandidates.Sum(f => f.Length));
        long hashedBytes = 0;
        long fullDone = 0;
        var full = new ConcurrentDictionary<(long, UInt128), ConcurrentBag<FileEntry>>();
        Parallel.ForEach(fullCandidates, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ct }, file =>
        {
            var h = CachedFullHash(file, ct, read =>
            {
                var b = Interlocked.Add(ref hashedBytes, read);
                if (throttle.ShouldReport())
                    progress?.Report(new DuplicateScanProgress(DuplicateScanPhase.FullHashing, 40 + b * 60d / totalBytes, seen, fullCandidates.Count, Interlocked.Read(ref fullDone), file.Path));
            });
            Interlocked.Increment(ref fullDone);
            if (h is null) return;
            full.GetOrAdd((file.Length, h.Value), _ => new ConcurrentBag<FileEntry>()).Add(file);
        });

        progress?.Report(new DuplicateScanProgress(DuplicateScanPhase.Grouping, 100, seen, fullCandidates.Count, fullCandidates.Count, null));

        return full
            .Where(kv => kv.Value.Count > 1)
            .Select(kv => new DuplicateGroup
            {
                Hash = $"{kv.Key.Item2:X32}",
                FileSize = kv.Key.Item1,
                Files = kv.Value
                    .Select(f => new DuplicateFile(f.Path, f.Length, f.LastWriteTimeUtc, SafeCreation(f.Path)))
                    .OrderBy(f => f.Path, PathUtil.Comparer)
                    .ToList(),
            })
            .OrderByDescending(g => g.WastedBytes)
            .ToList();
    }

    private static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);

    internal static ulong? QuickHash(string path, long length)
    {
        try
        {
            using var fs = OpenShared(path);
            var hasher = new XxHash64();
            var buffer = new byte[QuickChunk];
            var read = fs.ReadAtLeast(buffer, (int)Math.Min(QuickChunk, length), throwOnEndOfStream: false);
            hasher.Append(buffer.AsSpan(0, read));
            if (length > QuickChunk * 2)
            {
                fs.Seek(-QuickChunk, SeekOrigin.End);
                read = fs.ReadAtLeast(buffer, QuickChunk, throwOnEndOfStream: false);
                hasher.Append(buffer.AsSpan(0, read));
            }
            return hasher.GetCurrentHashAsUInt64();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static UInt128? FullHash(string path, CancellationToken ct, Action<int>? onRead = null)
    {
        try
        {
            using var fs = OpenShared(path);
            var hasher = new XxHash128();
            var buffer = new byte[1024 * 1024];
            int read;
            while ((read = fs.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                hasher.Append(buffer.AsSpan(0, read));
                onRead?.Invoke(read);
            }
            return hasher.GetCurrentHashAsUInt128();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static DateTime SafeCreation(string path)
    {
        try { return File.GetCreationTimeUtc(path); }
        catch { return DateTime.MinValue; }
    }
}
