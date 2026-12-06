using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Protection;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Tests;

public class CleaningServiceTests
{
    private sealed class FakeSystem : ISystemActionService
    {
        public List<string> Calls { get; } = new();
        public Task<ProcessResult> DeleteDriverPackageAsync(string oemInf, CancellationToken ct) { Calls.Add("driver:" + oemInf); return Task.FromResult(new ProcessResult(0, "", "")); }
        public Task<ProcessResult> DisableHibernationAsync(CancellationToken ct) { Calls.Add("hibernate"); return Task.FromResult(new ProcessResult(0, "", "")); }
        public Task<(int Deleted, string? Error)> DeleteOldRestorePointsAsync(CancellationToken ct) { Calls.Add("restore"); return Task.FromResult((2, (string?)null)); }
        public void OpenInExplorer(string path) { }
        public void OpenUri(string uri) { }
        public void LaunchDiskCleanup() { }
    }

    private static CleaningService Create(IProtectionService protection, FakeSystem? system = null, TimeSpan? pruneAge = null) =>
        new(protection, system ?? new FakeSystem(), NullLogService.Instance) { PruneMinimumAge = pruneAge ?? TimeSpan.FromMinutes(30) };

    private static ScanItem FileItem(string path) => new() { Path = path, CategoryId = "test", Size = new FileInfo(path).Length };

    [Fact]
    public async Task Deletes_only_the_given_files()
    {
        using var tmp = new TempDir();
        var a = tmp.File("a.tmp", 100);
        var b = tmp.File("b.tmp", 200);
        var keep = tmp.File("keep.tmp", 300);

        var result = await Create(Protection.With()).CleanAsync(new[] { FileItem(a), FileItem(b) }, new CleanOptions(), null, CancellationToken.None);

        Assert.False(File.Exists(a));
        Assert.False(File.Exists(b));
        Assert.True(File.Exists(keep));
        Assert.Equal(300, result.FreedBytes);
        Assert.Equal(2, result.RemovedCount);
    }

    [Fact]
    public async Task Dry_run_touches_nothing()
    {
        using var tmp = new TempDir();
        var a = tmp.File("a.tmp", 1000);
        var dir = tmp.Dir("cache");
        tmp.File(@"cache\x.bin", 500);

        var items = new[] { FileItem(a), new ScanItem { Path = dir, CategoryId = "t", Action = ItemActionKind.DeleteDirectory } };
        var result = await Create(Protection.With()).CleanAsync(items, new CleanOptions { DryRun = true }, null, CancellationToken.None);

        Assert.True(File.Exists(a));
        Assert.True(Directory.Exists(dir));
        Assert.True(result.DryRun);
        Assert.Equal(1500, result.FreedBytes);
        Assert.All(result.Outcomes, o => Assert.Equal(ItemStatus.Simulated, o.Status));
    }

    [Fact]
    public async Task Protection_is_rechecked_at_delete_time()
    {
        using var tmp = new TempDir();
        var safe = tmp.File(@"cache\a.tmp", 10);
        var dev = tmp.File(@"cache\node_modules\lib.js", 10);

        var result = await Create(Protection.With(Protection.Name("node_modules")))
            .CleanAsync(new[] { FileItem(safe), FileItem(dev) }, new CleanOptions(), null, CancellationToken.None);

        Assert.False(File.Exists(safe));
        Assert.True(File.Exists(dev));
        Assert.Equal(ItemStatus.Skipped, result.Outcomes.Single(o => o.Item.Path == dev).Status);
    }

    [Fact]
    public async Task Directory_delete_preserves_protected_children()
    {
        using var tmp = new TempDir();
        var root = tmp.Dir("leftover");
        tmp.File(@"leftover\a.dat", 10);
        tmp.File(@"leftover\sub\b.dat", 10);
        var protectedFile = tmp.File(@"leftover\proj\.git\HEAD", 5);

        var item = new ScanItem { Path = root, CategoryId = "t", Action = ItemActionKind.DeleteDirectory };
        var result = await Create(Protection.With(Protection.Name(".git"))).CleanAsync(new[] { item }, new CleanOptions(), null, CancellationToken.None);

        Assert.True(File.Exists(protectedFile));
        Assert.False(File.Exists(Path.Combine(root, "a.dat")));
        Assert.False(Directory.Exists(Path.Combine(root, "sub")));
        Assert.Equal(20, result.FreedBytes);
    }

    [Fact]
    public async Task Protected_root_directory_is_skipped_entirely()
    {
        using var tmp = new TempDir();
        var root = tmp.Dir("keepme");
        var f = tmp.File(@"keepme\a.dat", 10);
        var item = new ScanItem { Path = root, CategoryId = "t", Action = ItemActionKind.DeleteDirectory };

        var result = await Create(Protection.With(Protection.Folder(root))).CleanAsync(new[] { item }, new CleanOptions(), null, CancellationToken.None);

        Assert.True(File.Exists(f));
        Assert.Equal(ItemStatus.Skipped, result.Outcomes[0].Status);
    }

    [Fact]
    public async Task Missing_files_count_as_removed_without_bytes()
    {
        using var tmp = new TempDir();
        var item = new ScanItem { Path = Path.Combine(tmp.Path, "gone.tmp"), CategoryId = "t", Size = 99 };
        var result = await Create(Protection.With()).CleanAsync(new[] { item }, new CleanOptions(), null, CancellationToken.None);
        Assert.Equal(ItemStatus.Removed, result.Outcomes[0].Status);
        Assert.Equal(0, result.FreedBytes);
    }

    [Fact]
    public async Task Move_to_review_folder_keeps_the_file()
    {
        using var tmp = new TempDir();
        var file = tmp.File(@"photos\dup.jpg", 50);
        var review = Path.Combine(tmp.Path, "review");

        var result = await Create(Protection.With())
            .CleanAsync(new[] { FileItem(file) }, new CleanOptions { Mode = DeleteMode.MoveToFolder, MoveDestination = review }, null, CancellationToken.None);

        Assert.False(File.Exists(file));
        Assert.Single(Directory.GetFiles(review, "dup.jpg", SearchOption.AllDirectories));
        Assert.Equal(ItemStatus.Removed, result.Outcomes[0].Status);
    }

    [Fact]
    public async Task Special_actions_are_delegated_and_info_items_skipped()
    {
        var system = new FakeSystem();
        var items = new[]
        {
            new ScanItem { Path = "x", CategoryId = "driver-store", Action = ItemActionKind.DriverPackage, ActionArgument = "oem12.inf", Size = 10 },
            new ScanItem { Path = "y", CategoryId = "driver-store", Action = ItemActionKind.InfoOnly, Size = 10 },
            new ScanItem { Path = "z", CategoryId = "hibernation", Action = ItemActionKind.DisableHibernation, Size = 10 },
        };
        var result = await Create(Protection.With(), system).CleanAsync(items, new CleanOptions(), null, CancellationToken.None);

        Assert.Equal(new[] { "driver:oem12.inf", "hibernate" }, system.Calls);
        Assert.Equal(ItemStatus.Skipped, result.Outcomes[1].Status);
        Assert.Equal(20, result.FreedBytes);
    }

    [Fact]
    public async Task Cancellation_stops_processing()
    {
        using var tmp = new TempDir();
        var files = Enumerable.Range(0, 5).Select(i => tmp.File($"f{i}.tmp", 10)).ToList();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var result = await Create(Protection.With()).CleanAsync(files.Select(FileItem).ToList(), new CleanOptions(), null, cts.Token);
        Assert.True(result.WasCancelled);
        Assert.All(files, f => Assert.True(File.Exists(f)));
    }

    [Fact]
    public async Task Prune_roots_remove_empty_subfolders_but_not_the_root()
    {
        using var tmp = new TempDir();
        var root = tmp.Dir("temp");
        var file = tmp.File(@"temp\a\b\c.tmp", 10);
        var fresh = tmp.File(@"temp\fresh\x.tmp", 10);

        // With the age guard, just-created folders survive.
        await Create(Protection.With()).CleanAsync(new[] { FileItem(fresh) }, new CleanOptions { PruneRoots = new[] { root } }, null, CancellationToken.None);
        Assert.True(Directory.Exists(Path.Combine(root, "fresh")));

        await Create(Protection.With(), pruneAge: TimeSpan.Zero).CleanAsync(new[] { FileItem(file) }, new CleanOptions { PruneRoots = new[] { root } }, null, CancellationToken.None);

        Assert.True(Directory.Exists(root));
        Assert.False(Directory.Exists(Path.Combine(root, "a")));
    }
}
