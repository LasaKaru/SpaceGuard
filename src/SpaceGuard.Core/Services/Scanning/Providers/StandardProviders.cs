using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Scanning.Providers;

public sealed class UserTempProvider : LocationScanProvider
{
    public override CategoryInfo Info { get; } = new()
    {
        Id = "temp-user",
        Name = "Temporary files",
        Description = "Files apps leave behind in your Temp folder and the legacy internet cache. Recently modified files are skipped because they may still be in use.",
        Icon = "Temp",
        Order = 10,
    };

    protected override IEnumerable<ScanLocation> GetLocations(ScanContext ctx)
    {
        var age = TimeSpan.FromHours(ctx.Settings.MinTempFileAgeHours);
        yield return new ScanLocation(KnownPaths.UserTemp, MinAge: age, PruneEmptyFolders: true);
        yield return new ScanLocation(Local("Temp"), MinAge: age, PruneEmptyFolders: true);
        yield return new ScanLocation(Local("Microsoft", "Windows", "INetCache"), MinAge: age, PruneEmptyFolders: true);
    }
}

public sealed class SystemTempProvider : LocationScanProvider
{
    public override CategoryInfo Info { get; } = new()
    {
        Id = "temp-system",
        Name = "Windows temporary files",
        Description = "Temporary files created by Windows and installers in the Windows Temp folder.",
        Icon = "Windows",
        RequiresAdmin = true,
        Order = 20,
    };

    protected override IEnumerable<ScanLocation> GetLocations(ScanContext ctx)
    {
        yield return new ScanLocation(Win("Temp"), MinAge: TimeSpan.FromHours(Math.Max(24, ctx.Settings.MinTempFileAgeHours)), PruneEmptyFolders: true);
    }
}

public sealed class ThumbnailCacheProvider : LocationScanProvider
{
    public override CategoryInfo Info { get; } = new()
    {
        Id = "thumbnails",
        Name = "Thumbnail & icon cache",
        Description = "Explorer's cached thumbnails and icons. Windows rebuilds them automatically; files Explorer is using are skipped.",
        Icon = "Image",
        Order = 30,
    };

    protected override IEnumerable<ScanLocation> GetLocations(ScanContext ctx)
    {
        var explorer = Local("Microsoft", "Windows", "Explorer");
        yield return new ScanLocation(explorer, Recurse: false, Pattern: "thumbcache_*.db");
        yield return new ScanLocation(explorer, Recurse: false, Pattern: "iconcache_*.db");
    }
}

public sealed class PrefetchProvider : LocationScanProvider
{
    public override CategoryInfo Info { get; } = new()
    {
        Id = "prefetch",
        Name = "Prefetch data",
        Description = "Launch-acceleration traces. Windows recreates them, but apps may start a little slower until it does.",
        Icon = "Speed",
        Risk = RiskLevel.Review,
        SelectedByDefault = false,
        RequiresAdmin = true,
        IncludedInQuickScan = false,
        Order = 35,
    };

    protected override IEnumerable<ScanLocation> GetLocations(ScanContext ctx)
    {
        yield return new ScanLocation(Win("Prefetch"), Recurse: false, Pattern: "*.pf", MinAge: TimeSpan.FromDays(7));
    }
}

public sealed class WindowsUpdateProvider : LocationScanProvider
{
    public override CategoryInfo Info { get; } = new()
    {
        Id = "windows-update",
        Name = "Windows Update leftovers",
        Description = "Already-installed update packages kept in the Windows Update download cache. Files from the last 7 days are kept in case an update is still pending.",
        Icon = "Update",
        RequiresAdmin = true,
        Order = 40,
    };

    protected override IEnumerable<ScanLocation> GetLocations(ScanContext ctx)
    {
        yield return new ScanLocation(Win("SoftwareDistribution", "Download"), MinAge: TimeSpan.FromDays(7), PruneEmptyFolders: true);
    }
}

public sealed class DeliveryOptimizationProvider : LocationScanProvider
{
    public override CategoryInfo Info { get; } = new()
    {
        Id = "delivery-optimization",
        Name = "Delivery Optimization files",
        Description = "Update pieces Windows keeps to share with other PCs. Safe to remove; Windows downloads them again if needed.",
        Icon = "Network",
        RequiresAdmin = true,
        Order = 45,
    };

    protected override IEnumerable<ScanLocation> GetLocations(ScanContext ctx)
    {
        yield return new ScanLocation(Win("ServiceProfiles", "NetworkService", "AppData", "Local", "Microsoft", "Windows", "DeliveryOptimization", "Cache"), PruneEmptyFolders: true);
        yield return new ScanLocation(Win("SoftwareDistribution", "DeliveryOptimization"), PruneEmptyFolders: true);
    }
}

public sealed class LogFilesProvider : LocationScanProvider
{
    public override CategoryInfo Info { get; } = new()
    {
        Id = "logs",
        Name = "Log files",
        Description = "Old diagnostic logs written by Windows and the .NET runtime. Logs from the last 7 days are kept for troubleshooting.",
        Icon = "Log",
        Order = 50,
    };

    protected override IEnumerable<ScanLocation> GetLocations(ScanContext ctx)
    {
        var age = TimeSpan.FromDays(7);
        foreach (var pattern in new[] { "*.log", "*.etl", "*.old", "*.lo_" })
            yield return new ScanLocation(Win("Logs"), Pattern: pattern, MinAge: age);
        yield return new ScanLocation(Win("Logs", "CBS"), Pattern: "*.cab", MinAge: age);
        yield return new ScanLocation(Win("debug"), Recurse: false, Pattern: "*.log", MinAge: age);
        yield return new ScanLocation(Local("Microsoft", "CLR_v4.0", "UsageLogs"), Pattern: "*.log", MinAge: age);
        yield return new ScanLocation(Local("Microsoft", "CLR_v4.0_32", "UsageLogs"), Pattern: "*.log", MinAge: age);
    }
}

public sealed class CrashDumpsProvider : LocationScanProvider
{
    public override CategoryInfo Info { get; } = new()
    {
        Id = "crash-dumps",
        Name = "Crash dumps & error reports",
        Description = "Memory dumps and Windows Error Reporting files from past crashes. Only needed if you are actively debugging a crash.",
        Icon = "Bug",
        Order = 55,
    };

    protected override IEnumerable<ScanLocation> GetLocations(ScanContext ctx)
    {
        yield return new ScanLocation(KnownPaths.Windows, Recurse: false, Pattern: "MEMORY.DMP");
        yield return new ScanLocation(Win("Minidump"), Pattern: "*.dmp");
        yield return new ScanLocation(Win("LiveKernelReports"), Pattern: "*.dmp");
        yield return new ScanLocation(Local("CrashDumps"), Pattern: "*.dmp");
        foreach (var sub in new[] { "ReportArchive", "ReportQueue", "Temp" })
        {
            yield return new ScanLocation(ProgData("Microsoft", "Windows", "WER", sub), PruneEmptyFolders: true);
            yield return new ScanLocation(Local("Microsoft", "Windows", "WER", sub), PruneEmptyFolders: true);
        }
    }
}

public sealed class ShaderCacheProvider : LocationScanProvider
{
    public override CategoryInfo Info { get; } = new()
    {
        Id = "shader-cache",
        Name = "GPU shader cache",
        Description = "DirectX and graphics-driver shader caches. They are rebuilt automatically; the first launch of a game may stutter briefly.",
        Icon = "Gpu",
        Order = 60,
    };

    protected override IEnumerable<ScanLocation> GetLocations(ScanContext ctx)
    {
        var age = TimeSpan.FromDays(1);
        yield return new ScanLocation(Local("D3DSCache"), MinAge: age, PruneEmptyFolders: true);
        yield return new ScanLocation(Local("NVIDIA", "DXCache"), MinAge: age, PruneEmptyFolders: true);
        yield return new ScanLocation(Local("NVIDIA", "GLCache"), MinAge: age, PruneEmptyFolders: true);
        yield return new ScanLocation(Local("AMD", "DxCache"), MinAge: age, PruneEmptyFolders: true);
        yield return new ScanLocation(Local("AMD", "DxcCache"), MinAge: age, PruneEmptyFolders: true);
        yield return new ScanLocation(Local("AMD", "GLCache"), MinAge: age, PruneEmptyFolders: true);
        yield return new ScanLocation(Local("AMD", "VkCache"), MinAge: age, PruneEmptyFolders: true);
        yield return new ScanLocation(Local("Intel", "ShaderCache"), MinAge: age, PruneEmptyFolders: true);
        yield return new ScanLocation(ProgData("NVIDIA Corporation", "NV_Cache"), MinAge: age, PruneEmptyFolders: true);
    }
}
