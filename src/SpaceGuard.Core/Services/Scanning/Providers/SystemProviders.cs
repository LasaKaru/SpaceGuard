using System.Globalization;
using System.Management;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Scanning.Providers;

/// <summary>
/// Old versions of third-party driver packages in the Driver Store. Removal goes through
/// <c>pnputil /delete-driver</c> without /force, so Windows refuses to remove anything in use.
/// </summary>
public sealed class DriverStoreProvider : IScanProvider
{
    private static readonly Regex DriverVer = new(@"^\s*DriverVer\s*=\s*([0-9/\-]+)\s*,\s*([0-9.]+)", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);

    public CategoryInfo Info { get; } = new()
    {
        Id = "driver-store",
        Name = "Old driver packages",
        Description = "Superseded versions of drivers (often graphics drivers) kept in the Driver Store. Windows refuses to remove any driver that is still in use.",
        Group = CategoryGroup.Advanced,
        Icon = "Chip",
        Risk = RiskLevel.Advanced,
        SelectedByDefault = false,
        RequiresAdmin = true,
        IncludedInQuickScan = false,
        Warning = "Old drivers are what Windows uses to roll back a driver update. After removal, rolling back that driver is no longer possible.",
        Order = 210,
    };

    private static string Repository => Path.Combine(KnownPaths.System32, "DriverStore", "FileRepository");

    public bool AppliesTo(ScanContext ctx) => OperatingSystem.IsWindows() && ctx.IncludesSystemDrive && Directory.Exists(Repository);

    public Task<CategoryScanResult> ScanAsync(ScanContext ctx, CancellationToken ct)
    {
        var result = new CategoryScanResult { Category = Info };
        var oemByHash = PublishedInfHashes();
        var packages = new List<DriverPackageInfo>();

        foreach (var dir in FastFileEnumerator.EnumerateDirectories(Repository, ct))
        {
            var parsed = ParseFolderName(PathUtil.GetFileName(dir.Path));
            if (parsed is null) continue;
            var inf = Path.Combine(dir.Path, parsed.Value.InfName);
            var (date, version) = ReadDriverVersion(inf);
            packages.Add(new DriverPackageInfo(dir.Path, parsed.Value.InfName, parsed.Value.Arch, date, version, inf));
        }

        foreach (var group in packages.GroupBy(p => p.InfName + "|" + p.Arch, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            var ordered = group.OrderByDescending(p => p.Date).ThenByDescending(p => p.Version).ToList();
            foreach (var old in ordered.Skip(1))
            {
                ct.ThrowIfCancellationRequested();
                ctx.ReportVisiting(old.Folder);
                var (bytes, files, _) = FastFileEnumerator.Measure(old.Folder, null, ct);
                var oem = oemByHash.TryGetValue(HashFile(old.InfPath) ?? string.Empty, out var name) ? name : null;
                result.Items.Add(new ScanItem
                {
                    Path = old.Folder,
                    CategoryId = Info.Id,
                    Size = bytes,
                    FileCount = files,
                    LastModifiedUtc = old.Date,
                    DisplayName = $"{old.InfName} {old.Version}",
                    Detail = oem is null
                        ? "Built-in package — not removable"
                        : $"{oem} · {old.Date:d} · newer version {ordered[0].Version} installed",
                    Action = oem is null ? ItemActionKind.InfoOnly : ItemActionKind.DriverPackage,
                    ActionArgument = oem,
                });
                if (oem is not null) ctx.ReportFound(old.Folder, bytes);
            }
        }

        if (!ctx.IsElevated && result.Items.Count > 0) result.Note = "Administrator rights are required to remove driver packages.";
        return Task.FromResult(result);
    }

    internal static (string InfName, string Arch)? ParseFolderName(string folder)
    {
        // e.g. nv_dispi.inf_amd64_8a2b3c4d5e6f7a8b
        var idx = folder.IndexOf(".inf_", StringComparison.OrdinalIgnoreCase);
        if (idx <= 0) return null;
        var infName = folder[..(idx + 4)];
        var rest = folder[(idx + 5)..];
        var underscore = rest.IndexOf('_');
        var arch = underscore > 0 ? rest[..underscore] : rest;
        return (infName, arch);
    }

    internal static (DateTime Date, Version Version) ParseDriverVer(string infText)
    {
        var m = DriverVer.Match(infText);
        if (!m.Success) return (DateTime.MinValue, new Version(0, 0));
        DateTime.TryParseExact(m.Groups[1].Value.Replace('-', '/'), new[] { "MM/dd/yyyy", "M/d/yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date);
        Version.TryParse(m.Groups[2].Value.Trim('.'), out var version);
        return (date, version ?? new Version(0, 0));
    }

    private static (DateTime, Version) ReadDriverVersion(string inf)
    {
        try
        {
            if (!File.Exists(inf)) return (DateTime.MinValue, new Version(0, 0));
            using var reader = new StreamReader(inf, detectEncodingFromByteOrderMarks: true);
            var buffer = new char[64 * 1024];
            var read = reader.Read(buffer, 0, buffer.Length);
            return ParseDriverVer(new string(buffer, 0, read));
        }
        catch
        {
            return (DateTime.MinValue, new Version(0, 0));
        }
    }

    private static Dictionary<string, string> PublishedInfHashes()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var infDir = Path.Combine(KnownPaths.Windows, "INF");
        foreach (var file in FastFileEnumerator.EnumerateFiles(infDir, recurse: false, searchPattern: "oem*.inf"))
        {
            var hash = HashFile(file.Path);
            if (hash is not null) map.TryAdd(hash, PathUtil.GetFileName(file.Path));
        }
        return map;
    }

    private static string? HashFile(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch
        {
            return null;
        }
    }

    private sealed record DriverPackageInfo(string Folder, string InfName, string Arch, DateTime Date, Version Version, string InfPath);
}

/// <summary>hiberfil.sys analysis with an optional "turn hibernation off" action.</summary>
public sealed class HibernationProvider : IScanProvider
{
    public CategoryInfo Info { get; } = new()
    {
        Id = "hibernation",
        Name = "Hibernation file",
        Description = "hiberfil.sys stores memory contents for hibernation and Fast Startup. Turning hibernation off removes it.",
        Group = CategoryGroup.Advanced,
        Icon = "Moon",
        Risk = RiskLevel.Advanced,
        SelectedByDefault = false,
        RequiresAdmin = true,
        IncludedInQuickScan = false,
        Warning = "Turning hibernation off also disables Fast Startup and the Hibernate power option. You can re-enable it with \"powercfg /hibernate on\".",
        Order = 220,
    };

    private static string HiberFile => Path.Combine(KnownPaths.SystemDriveRoot, "hiberfil.sys");

    public bool AppliesTo(ScanContext ctx) => OperatingSystem.IsWindows() && ctx.IncludesSystemDrive;

    public Task<CategoryScanResult> ScanAsync(ScanContext ctx, CancellationToken ct)
    {
        var result = new CategoryScanResult { Category = Info };
        long size = 0;
        try
        {
            var fi = new FileInfo(HiberFile);
            if (fi.Exists) size = fi.Length;
        }
        catch
        {
            // Access to hiberfil.sys metadata can be denied; treat as unknown.
        }

        if (size > 0)
        {
            result.Items.Add(new ScanItem
            {
                Path = HiberFile,
                CategoryId = Info.Id,
                Size = size,
                DisplayName = "Turn off hibernation (removes hiberfil.sys)",
                Detail = "Also disables Fast Startup",
                Action = ItemActionKind.DisableHibernation,
            });
            ctx.ReportFound(HiberFile, size);
        }
        else
        {
            result.Note = "Hibernation is already off.";
        }
        return Task.FromResult(result);
    }
}

/// <summary>System Restore points: offers to delete all but the most recent one.</summary>
public sealed class RestorePointsProvider : IScanProvider
{
    public CategoryInfo Info { get; } = new()
    {
        Id = "restore-points",
        Name = "Older system restore points",
        Description = "Shadow copies used by System Restore. SpaceGuard only offers to remove the older ones and always keeps the most recent restore point.",
        Group = CategoryGroup.Advanced,
        Icon = "Restore",
        Risk = RiskLevel.Advanced,
        SelectedByDefault = false,
        RequiresAdmin = true,
        IncludedInQuickScan = false,
        Warning = "You will not be able to restore your PC to any of the older restore points. The most recent one is kept.",
        Order = 230,
    };

    public bool AppliesTo(ScanContext ctx) => OperatingSystem.IsWindows() && ctx.IncludesSystemDrive && ctx.IsElevated;

    public Task<CategoryScanResult> ScanAsync(ScanContext ctx, CancellationToken ct)
    {
        var result = new CategoryScanResult { Category = Info };
        try
        {
            var shadows = new List<(string Id, DateTime Created)>();
            using (var searcher = new ManagementObjectSearcher("SELECT ID, InstallDate FROM Win32_ShadowCopy"))
            {
                foreach (ManagementObject mo in searcher.Get())
                {
                    using (mo)
                    {
                        var id = mo["ID"]?.ToString();
                        var created = mo["InstallDate"] is string s ? ManagementDateTimeConverter.ToDateTime(s) : DateTime.MinValue;
                        if (id is not null) shadows.Add((id, created));
                    }
                }
            }

            long used = 0;
            using (var searcher = new ManagementObjectSearcher("SELECT UsedSpace FROM Win32_ShadowStorage"))
            {
                foreach (ManagementObject mo in searcher.Get())
                    using (mo) used += Convert.ToInt64(mo["UsedSpace"] ?? 0L, CultureInfo.InvariantCulture);
            }

            if (shadows.Count > 1)
            {
                var older = shadows.Count - 1;
                var estimate = used * older / shadows.Count;
                result.Items.Add(new ScanItem
                {
                    Path = "System Restore",
                    CategoryId = Info.Id,
                    Size = estimate,
                    IsEstimate = true,
                    DisplayName = $"{older} older restore point{(older == 1 ? "" : "s")}",
                    Detail = $"Most recent from {shadows.Max(s => s.Created):g} is kept",
                    Action = ItemActionKind.DeleteOldRestorePoints,
                    ActionArgument = ctx.SystemDriveRoot,
                });
                ctx.ReportFound("System Restore", estimate);
            }
            else
            {
                result.Note = shadows.Count == 1 ? "Only one restore point exists; it is kept." : "No restore points found.";
            }
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or PlatformNotSupportedException)
        {
            result.Note = "Restore point information is unavailable.";
        }
        return Task.FromResult(result);
    }
}
