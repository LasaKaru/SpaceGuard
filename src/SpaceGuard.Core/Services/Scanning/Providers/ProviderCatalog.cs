namespace SpaceGuard.Core.Services.Scanning.Providers;

public static class ProviderCatalog
{
    /// <summary>All built-in scan categories.</summary>
    public static IEnumerable<IScanProvider> CreateAll()
    {
        yield return new RecycleBinProvider();
        yield return new UserTempProvider();
        yield return new SystemTempProvider();
        yield return new ThumbnailCacheProvider();
        yield return new PrefetchProvider();
        yield return new WindowsUpdateProvider();
        yield return new DeliveryOptimizationProvider();
        yield return new LogFilesProvider();
        yield return new CrashDumpsProvider();
        yield return new ShaderCacheProvider();
        yield return new ChkdskFragmentsProvider();
        foreach (var browser in BrowserCacheProvider.CreateAll()) yield return browser;
        foreach (var app in AppCacheProvider.CreateAll()) yield return app;
        foreach (var trace in BrowserTracesProvider.CreateAll()) yield return trace;
        yield return new ResidualFilesProvider();
        yield return new EmptyFoldersProvider();
        yield return new OldWindowsProvider();
        yield return new DriverStoreProvider();
        yield return new HibernationProvider();
        yield return new RestorePointsProvider();
    }
}
