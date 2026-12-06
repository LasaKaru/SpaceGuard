using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Duplicates;
using SpaceGuard.Core.Services.LargeFiles;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Tests;

public class FinderTests
{
    [Fact]
    public async Task Finds_exact_duplicates_only()
    {
        using var tmp = new TempDir();
        tmp.File(@"a\photo.jpg", 50_000, fill: 7);
        tmp.File(@"b\photo-copy.jpg", 50_000, fill: 7);
        tmp.File(@"c\photo (2).jpg", 50_000, fill: 7);
        tmp.File(@"d\same-size-different.jpg", 50_000, fill: 8);
        tmp.File(@"e\small.txt", 10, fill: 7);

        var finder = new DuplicateFinderService(Protection.With(), NullLogService.Instance);
        var groups = await finder.FindAsync(new DuplicateScanOptions { Roots = new[] { tmp.Path }, MinimumSize = 1024 }, null, CancellationToken.None);

        var group = Assert.Single(groups);
        Assert.Equal(3, group.Files.Count);
        Assert.Equal(100_000, group.WastedBytes);
        Assert.DoesNotContain(group.Files, f => f.Path.Contains("different"));
    }

    [Fact]
    public async Task Duplicates_differing_only_in_the_middle_are_not_grouped()
    {
        using var tmp = new TempDir();
        var a = tmp.File("one.bin", 200_000, fill: 1);
        var b = tmp.File("two.bin", 200_000, fill: 1);
        // Same head and tail (quick hash matches) but different middle byte.
        var bytes = File.ReadAllBytes(b);
        bytes[100_000] = 9;
        File.WriteAllBytes(b, bytes);

        var finder = new DuplicateFinderService(Protection.With(), NullLogService.Instance);
        var groups = await finder.FindAsync(new DuplicateScanOptions { Roots = new[] { tmp.Path }, MinimumSize = 1 }, null, CancellationToken.None);

        Assert.Empty(groups);
        Assert.Equal(DuplicateFinderService.QuickHash(a, 200_000), DuplicateFinderService.QuickHash(b, 200_000));
    }

    [Fact]
    public async Task Protected_folders_are_excluded_from_duplicates()
    {
        using var tmp = new TempDir();
        tmp.File(@"x\lib.js", 5000, fill: 3);
        tmp.File(@"y\node_modules\lib.js", 5000, fill: 3);

        var finder = new DuplicateFinderService(Protection.With(Protection.Name("node_modules")), NullLogService.Instance);
        var groups = await finder.FindAsync(new DuplicateScanOptions { Roots = new[] { tmp.Path }, MinimumSize = 1 }, null, CancellationToken.None);
        Assert.Empty(groups);
    }

    [Fact]
    public async Task Overlapping_roots_do_not_create_fake_duplicates()
    {
        using var tmp = new TempDir();
        tmp.File(@"a\file.bin", 5000);
        var finder = new DuplicateFinderService(Protection.With(), NullLogService.Instance);
        var groups = await finder.FindAsync(new DuplicateScanOptions { Roots = new[] { tmp.Path, Path.Combine(tmp.Path, "a") }, MinimumSize = 1 }, null, CancellationToken.None);
        Assert.Empty(groups);
    }

    [Fact]
    public async Task Large_files_returns_top_n_sorted_and_flags_protected()
    {
        using var tmp = new TempDir();
        tmp.File("small.bin", 1_000);
        tmp.File("medium.bin", 50_000);
        tmp.File("big.iso", 120_000);
        tmp.File("huge.mkv", 300_000);
        tmp.File(@"keep\disk.vhdx", 200_000);

        var service = new LargeFileService(Protection.With(Protection.Pattern("*.vhdx")));
        var results = await service.FindAsync(new LargeFileOptions { Roots = new[] { tmp.Path }, MinimumSize = 10_000, MaxResults = 3 }, null, CancellationToken.None);

        Assert.Equal(new[] { "huge.mkv", "disk.vhdx", "big.iso" }, results.Select(r => r.Name));
        Assert.True(results[1].IsProtected);
        Assert.False(results[0].IsProtected);
    }

    [Fact]
    public async Task Large_files_filters_by_kind_and_age()
    {
        using var tmp = new TempDir();
        tmp.File("old.mkv", 50_000, modifiedUtc: DateTime.UtcNow.AddYears(-2));
        tmp.File("new.mkv", 50_000);
        tmp.File("old.zip", 50_000, modifiedUtc: DateTime.UtcNow.AddYears(-2));

        var service = new LargeFileService(Protection.With());
        var results = await service.FindAsync(new LargeFileOptions
        {
            Roots = new[] { tmp.Path },
            MinimumSize = 1,
            Kinds = new[] { FileKind.Video },
            NotModifiedSinceUtc = DateTime.UtcNow.AddYears(-1),
        }, null, CancellationToken.None);

        Assert.Equal("old.mkv", Assert.Single(results).Name);
    }
}
