using System.Globalization;
using System.Management;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;

namespace SpaceGuard.Core.Services.Optimization;

public interface IDiskHealthService
{
    Task<IReadOnlyList<DiskHealthInfo>> GetDisksAsync(CancellationToken ct = default);
}

/// <summary>Read-only physical disk overview via the Windows Storage WMI provider.</summary>
public sealed class DiskHealthService : IDiskHealthService
{
    private readonly ILogService _log;

    public DiskHealthService(ILogService log) => _log = log;

    public Task<IReadOnlyList<DiskHealthInfo>> GetDisksAsync(CancellationToken ct = default) => Task.Run<IReadOnlyList<DiskHealthInfo>>(() =>
    {
        var list = new List<DiskHealthInfo>();
        if (!OperatingSystem.IsWindows()) return list;
        try
        {
            var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT FriendlyName, MediaType, BusType, Size, HealthStatus FROM MSFT_PhysicalDisk"));
            foreach (ManagementObject mo in searcher.Get())
            {
                using (mo)
                {
                    var health = Convert.ToInt32(mo["HealthStatus"] ?? 3, CultureInfo.InvariantCulture) switch
                    {
                        0 => DiskHealthStatus.Healthy,
                        1 => DiskHealthStatus.Warning,
                        2 => DiskHealthStatus.Unhealthy,
                        _ => DiskHealthStatus.Unknown,
                    };
                    var media = Convert.ToInt32(mo["MediaType"] ?? 0, CultureInfo.InvariantCulture) switch
                    {
                        3 => "HDD",
                        4 => "SSD",
                        5 => "SCM",
                        _ => "Disk",
                    };
                    var bus = Convert.ToInt32(mo["BusType"] ?? 0, CultureInfo.InvariantCulture) switch
                    {
                        7 => "USB",
                        11 => "SATA",
                        17 => "NVMe",
                        8 => "RAID",
                        10 => "SAS",
                        _ => "Other",
                    };
                    list.Add(new DiskHealthInfo(
                        mo["FriendlyName"]?.ToString() ?? "Disk",
                        media,
                        bus,
                        Convert.ToInt64(mo["Size"] ?? 0L, CultureInfo.InvariantCulture),
                        health,
                        health switch
                        {
                            DiskHealthStatus.Healthy => "Healthy",
                            DiskHealthStatus.Warning => "Warning – back up your data",
                            DiskHealthStatus.Unhealthy => "Unhealthy – back up immediately",
                            _ => "Unknown",
                        }));
                }
            }
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or PlatformNotSupportedException)
        {
            _log.Warn($"Disk health unavailable: {ex.Message}");
        }
        return list;
    }, ct);
}
