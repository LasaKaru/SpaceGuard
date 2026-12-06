using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Drives;

public interface IDriveService
{
    /// <summary>Ready fixed and removable drives, system drive first.</summary>
    IReadOnlyList<DriveModel> GetDrives();
    DriveModel? GetSystemDrive();
}

public sealed class DriveService : IDriveService
{
    private readonly ILogService _log;

    public DriveService(ILogService log) => _log = log;

    public IReadOnlyList<DriveModel> GetDrives()
    {
        var systemRoot = KnownPaths.SystemDriveRoot;
        var list = new List<DriveModel>();
        foreach (var drive in SafeGetDrives())
        {
            try
            {
                if (!drive.IsReady) continue;
                if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
                var root = drive.RootDirectory.FullName;
                var name = root.TrimEnd('\\', '/');
                if (name.Length == 0) name = root;
                var label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                    ? (drive.DriveType == DriveType.Removable ? "USB Drive" : "Local Disk")
                    : drive.VolumeLabel;
                list.Add(new DriveModel(root, name, label, drive.DriveFormat, drive.DriveType, drive.TotalSize, drive.AvailableFreeSpace,
                    string.Equals(PathUtil.Normalize(root), systemRoot, PathUtil.Comparison)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"Drive {drive.Name} unavailable: {ex.Message}");
            }
        }

        return list.OrderByDescending(d => d.IsSystemDrive).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public DriveModel? GetSystemDrive() => GetDrives().FirstOrDefault(d => d.IsSystemDrive);

    private DriveInfo[] SafeGetDrives()
    {
        try { return DriveInfo.GetDrives(); }
        catch (Exception ex)
        {
            _log.Error("Could not enumerate drives.", ex);
            return Array.Empty<DriveInfo>();
        }
    }
}
