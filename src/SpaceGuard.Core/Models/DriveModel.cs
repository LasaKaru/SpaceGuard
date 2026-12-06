namespace SpaceGuard.Core.Models;

public sealed record DriveModel(
    string RootPath,
    string Name,
    string Label,
    string Format,
    DriveType DriveType,
    long TotalBytes,
    long FreeBytes,
    bool IsSystemDrive)
{
    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);
    public double UsedPercent => TotalBytes <= 0 ? 0 : UsedBytes * 100d / TotalBytes;
    public double FreePercent => 100 - UsedPercent;

    public string TypeText => DriveType switch
    {
        DriveType.Fixed => IsSystemDrive ? "System drive" : "Local disk",
        DriveType.Removable => "Removable",
        DriveType.Network => "Network",
        _ => DriveType.ToString(),
    };
}
