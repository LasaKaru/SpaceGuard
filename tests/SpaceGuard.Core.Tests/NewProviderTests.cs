using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Scanning;
using SpaceGuard.Core.Services.Scanning.Providers;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Tests;

public class NewProviderTests
{
    private static ScanContext ContextFor(string path, Services.Protection.IProtectionService? protection = null) =>
        new(new[] { PathUtil.GetRoot(PathUtil.Normalize(path)) }, protection ?? Protection.With(), new AppSettings(), null, 1);

    [Fact]
    public async Task App_cache_collects_only_cache_folders()
    {
        using var tmp = new TempDir();
        var app = tmp.Dir("discord");
        var cache = tmp.File(@"discord\Cache\Cache_Data\data_1", 1000);
        var gpu = tmp.File(@"discord\GPUCache\data_0", 500);
        tmp.File(@"discord\Local Storage\leveldb\000003.log", 700); // sign-in/session data: must stay
        tmp.File(@"discord\settings.json", 100);

        var provider = new AppCacheProvider(new CategoryInfo { Id = "x", Name = "x", Description = "x", Group = CategoryGroup.Apps }, new[] { app });
        var ctx = ContextFor(app);
        Assert.True(provider.AppliesTo(ctx));

        var result = await provider.ScanAsync(ctx, CancellationToken.None);
        var paths = result.Items.Select(i => i.Path).ToHashSet(PathUtil.Comparer);
        Assert.Equal(2, paths.Count);
        Assert.Contains(PathUtil.Normalize(cache), paths.Select(PathUtil.Normalize));
        Assert.Contains(PathUtil.Normalize(gpu), paths.Select(PathUtil.Normalize));
        Assert.Equal(1500, result.Items.Sum(i => i.Size));
    }

    [Fact]
    public async Task App_cache_respects_protection()
    {
        using var tmp = new TempDir();
        var app = tmp.Dir("Code");
        tmp.File(@"Code\CachedData\abc\file.bin", 300);
        var provider = new AppCacheProvider(new CategoryInfo { Id = "x", Name = "x", Description = "x" }, new[] { app }, new[] { "CachedData" });

        var result = await provider.ScanAsync(ContextFor(app, Protection.With(Protection.Folder(app))), CancellationToken.None);
        Assert.Empty(result.Items);
    }

    [Fact]
    public void Missing_app_does_not_apply()
    {
        var provider = new AppCacheProvider(new CategoryInfo { Id = "x", Name = "x", Description = "x" }, new[] { Path.Combine(Path.GetTempPath(), "nope-" + Guid.NewGuid()) });
        Assert.False(provider.AppliesTo(ContextFor(Path.GetTempPath())));
    }

    [Fact]
    public void Catalog_ids_are_unique_and_include_new_categories()
    {
        var ids = ProviderCatalog.CreateAll().Select(p => p.Info.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Contains("app-teams", ids);
        Assert.Contains("app-vscode", ids);
        Assert.Contains("browser-opera", ids);
        Assert.Contains("browser-vivaldi", ids);
        Assert.All(ProviderCatalog.CreateAll().Where(p => p.Info.Group == CategoryGroup.Apps), p => Assert.Equal(RiskLevel.Safe, p.Info.Risk));
    }
}
