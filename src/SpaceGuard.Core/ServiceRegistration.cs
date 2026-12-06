using Microsoft.Extensions.DependencyInjection;
using SpaceGuard.Core.Services.Analyzer;
using SpaceGuard.Core.Services.Apps;
using SpaceGuard.Core.Services.RegistryCleaning;
using SpaceGuard.Core.Services.Updates;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Services.Drives;
using SpaceGuard.Core.Services.Duplicates;
using SpaceGuard.Core.Services.Insights;
using SpaceGuard.Core.Services.LargeFiles;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Optimization;
using SpaceGuard.Core.Services.Protection;
using SpaceGuard.Core.Services.Reports;
using SpaceGuard.Core.Services.Scanning;
using SpaceGuard.Core.Services.Scanning.Providers;
using SpaceGuard.Core.Services.Scheduling;
using SpaceGuard.Core.Services.Security;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Services.Startup;

namespace SpaceGuard.Core;

public static class ServiceRegistration
{
    /// <summary>Registers every non-UI SpaceGuard service.</summary>
    public static IServiceCollection AddSpaceGuardCore(this IServiceCollection services)
    {
        services.AddSingleton<ILogService, FileLogService>();
        services.AddSingleton<ISettingsService>(sp => new JsonSettingsService(sp.GetRequiredService<ILogService>()));
        services.AddSingleton<IHistoryService, JsonHistoryService>();
        services.AddSingleton<IProtectionService, ProtectionService>();
        services.AddSingleton<IDriveService, DriveService>();

        foreach (var provider in ProviderCatalog.CreateAll())
            services.AddSingleton(typeof(IScanProvider), provider);
        services.AddSingleton<IScanService, ScanService>();

        services.AddSingleton<ISystemActionService, SystemActionService>();
        services.AddSingleton<ICleaningService, CleaningService>();
        services.AddSingleton<IFileHashCache, FileHashCache>();
        services.AddSingleton<IDuplicateFinderService, DuplicateFinderService>();
        services.AddSingleton<ILargeFileService, LargeFileService>();
        services.AddSingleton<ISpaceAnalyzerService, SpaceAnalyzerService>();
        services.AddSingleton<IStartupService, StartupService>();
        services.AddSingleton<IAutoStartService, AutoStartService>();
        services.AddSingleton<IOptimizationService, OptimizationService>();
        services.AddSingleton<IDiskHealthService, DiskHealthService>();
        services.AddSingleton<IScheduleService, ScheduleService>();
        services.AddSingleton<IScheduledCleanupRunner, ScheduledCleanupRunner>();
        services.AddSingleton<IPasswordService, PasswordService>();
        services.AddSingleton<IReportService, ReportService>();
        services.AddSingleton<ISpaceTrendService, SpaceTrendService>();
        services.AddSingleton<IInsightsService, InsightsService>();
        services.AddSingleton<IInstalledAppsService, InstalledAppsService>();
        services.AddSingleton<IRegistryCleanerService, RegistryCleanerService>();
        services.AddSingleton<IAppLeftoverService, AppLeftoverService>();
        services.AddSingleton<IUpdateService, UpdateService>();
        return services;
    }
}
