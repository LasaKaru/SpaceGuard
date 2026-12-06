using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Duplicates;
using SpaceGuard.Core.Services.Logging;

namespace SpaceGuard.Core.Tests;

public class HashCacheTests
{
    private static readonly DateTime Stamp = new(2026, 10, 1, 8, 30, 0, DateTimeKind.Utc);

    [Fact]
    public void Entry_is_reused_only_when_size_and_time_match()
    {
        using var tmp = new TempDir();
        var cache = new FileHashCache(Path.Combine(tmp.Path, "cache.json"), NullLogService.Instance, () => Stamp);
        cache.SetQuick(@"C:\a.bin", 100, Stamp, 42);
        cache.SetFull(@"C:\a.bin", 100, Stamp, new UInt128(1, 2));

        Assert.True(cache.TryGetQuick(@"c:\A.BIN", 100, Stamp, out var q));
        Assert.Equal(42UL, q);
        Assert.True(cache.TryGetFull(@"C:\a.bin", 100, Stamp, out var f));
        Assert.Equal(new UInt128(1, 2), f);

        Assert.False(cache.TryGetQuick(@"C:\a.bin", 101, Stamp, out _));
        Assert.False(cache.TryGetFull(@"C:\a.bin", 100, Stamp.AddSeconds(1), out _));
    }

    [Fact]
    public void Changed_file_replaces_old_hashes()
    {
        using var tmp = new TempDir();
        var cache = new FileHashCache(Path.Combine(tmp.Path, "cache.json"), NullLogService.Instance, () => Stamp);
        cache.SetQuick("x", 10, Stamp, 1);
        cache.SetFull("x", 10, Stamp, 5);
        cache.SetQuick("x", 20, Stamp.AddHours(1), 2);

        Assert.True(cache.TryGetQuick("x", 20, Stamp.AddHours(1), out var q));
        Assert.Equal(2UL, q);
        Assert.False(cache.TryGetFull("x", 20, Stamp.AddHours(1), out _)); // old full hash dropped
    }

    [Fact]
    public void Survives_a_restart()
    {
        using var tmp = new TempDir();
        var file = Path.Combine(tmp.Path, "cache.json");
        var cache = new FileHashCache(file, NullLogService.Instance, () => Stamp);
        cache.SetFull("p", 7, Stamp, UInt128.MaxValue);
        cache.Save();

        var reloaded = new FileHashCache(file, NullLogService.Instance, () => Stamp);
        Assert.True(reloaded.TryGetFull("p", 7, Stamp, out var h));
        Assert.Equal(UInt128.MaxValue, h);
    }

    [Fact]
    public void Corrupt_file_is_ignored()
    {
        using var tmp = new TempDir();
        var file = Path.Combine(tmp.Path, "cache.json");
        File.WriteAllText(file, "{ not json");
        var cache = new FileHashCache(file, NullLogService.Instance, () => Stamp);
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void Old_entries_are_pruned()
    {
        using var tmp = new TempDir();
        var now = Stamp;
        var cache = new FileHashCache(Path.Combine(tmp.Path, "cache.json"), NullLogService.Instance, () => now);
        cache.SetQuick("old", 1, Stamp, 1);
        now = Stamp.AddDays(FileHashCache.MaxAge.TotalDays + 5);
        cache.SetQuick("new", 1, Stamp, 2);

        cache.Prune();

        Assert.False(cache.TryGetQuick("old", 1, Stamp, out _));
        Assert.True(cache.TryGetQuick("new", 1, Stamp, out _));
    }

    [Fact]
    public async Task Finder_fills_and_uses_the_cache()
    {
        using var tmp = new TempDir();
        var a = tmp.File("a.bin", 40_000, fill: 3);
        var b = tmp.File("b.bin", 40_000, fill: 3);
        var cache = new FileHashCache(Path.Combine(tmp.Path, "cache.json"), NullLogService.Instance, () => DateTime.UtcNow);
        var finder = new DuplicateFinderService(Protection.With(), NullLogService.Instance, cache);
        var options = new DuplicateScanOptions { Roots = new[] { tmp.Path }, MinimumSize = 1024 };

        Assert.Single(await finder.FindAsync(options, null, CancellationToken.None));
        Assert.Equal(2, cache.Count);

        // Poison one cached full hash: if the finder really reads the cache, the pair no longer matches.
        var info = new FileInfo(b);
        cache.SetFull(info.FullName, info.Length, info.LastWriteTimeUtc, new UInt128(9, 9));
        Assert.Empty(await finder.FindAsync(options, null, CancellationToken.None));

        // Touching the file invalidates the poisoned entry and the duplicate is found again.
        File.SetLastWriteTimeUtc(b, DateTime.UtcNow.AddMinutes(-5));
        Assert.Single(await finder.FindAsync(options, null, CancellationToken.None));
    }
}
