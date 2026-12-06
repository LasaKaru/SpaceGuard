using System.Text;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Scanning.Providers;

public sealed class RecycleBinProvider : IScanProvider
{
    public CategoryInfo Info { get; } = new()
    {
        Id = "recycle-bin",
        Name = "Recycle Bin",
        Description = "Files you already deleted. Emptying is permanent — review the list if you might need something back.",
        Group = CategoryGroup.User,
        Icon = "Recycle",
        Risk = RiskLevel.Review,
        SelectedByDefault = false,
        IsPerDrive = true,
        Order = 5,
    };

    public bool AppliesTo(ScanContext ctx) => ElevationHelper.CurrentUserSid is not null;

    public Task<CategoryScanResult> ScanAsync(ScanContext ctx, CancellationToken ct)
    {
        var result = new CategoryScanResult { Category = Info };
        var sid = ElevationHelper.CurrentUserSid;
        if (sid is null) return Task.FromResult(result);

        foreach (var drive in ctx.Drives)
        {
            ct.ThrowIfCancellationRequested();
            var bin = Path.Combine(drive, "$Recycle.Bin", sid);
            ctx.ReportVisiting(bin);
            foreach (var info in FastFileEnumerator.EnumerateFiles(bin, recurse: false, searchPattern: "$I*", ct: ct))
            {
                var entry = TryParseInfoFile(info.Path);
                if (entry is null) continue;
                var dataPath = Path.Combine(bin, "$R" + PathUtil.GetFileName(info.Path)[2..]);
                if (!File.Exists(dataPath) && !Directory.Exists(dataPath)) continue;

                result.Items.Add(new ScanItem
                {
                    Path = dataPath,
                    CategoryId = Info.Id,
                    Size = entry.Value.Size,
                    LastModifiedUtc = entry.Value.DeletedUtc,
                    DisplayName = PathUtil.GetFileName(entry.Value.OriginalPath),
                    Detail = $"Deleted from {PathUtil.GetDirectory(entry.Value.OriginalPath)}",
                    Action = ItemActionKind.RecycleBinEntry,
                    CompanionPaths = new[] { info.Path },
                });
                ctx.ReportFound(dataPath, entry.Value.Size);
            }
        }

        return Task.FromResult(result);
    }

    /// <summary>Parses a Recycle Bin "$I" metadata file (Vista+ v1 and Windows 10+ v2 formats).</summary>
    internal static (string OriginalPath, long Size, DateTime DeletedUtc)? TryParseInfoFile(string path)
    {
        try
        {
            return ParseInfo(File.ReadAllBytes(path));
        }
        catch
        {
            return null;
        }
    }

    internal static (string OriginalPath, long Size, DateTime DeletedUtc)? ParseInfo(byte[] data)
    {
        if (data.Length < 24) return null;
        var version = BitConverter.ToInt64(data, 0);
        var size = BitConverter.ToInt64(data, 8);
        var fileTime = BitConverter.ToInt64(data, 16);
        var deleted = fileTime > 0 ? DateTime.FromFileTimeUtc(fileTime) : DateTime.MinValue;

        string name;
        if (version == 1)
        {
            var len = Math.Min(520, data.Length - 24);
            name = Encoding.Unicode.GetString(data, 24, len);
        }
        else if (version == 2)
        {
            if (data.Length < 28) return null;
            var chars = BitConverter.ToInt32(data, 24);
            var len = Math.Min(chars * 2, data.Length - 28);
            if (len <= 0) return null;
            name = Encoding.Unicode.GetString(data, 28, len);
        }
        else
        {
            return null;
        }

        var nul = name.IndexOf('\0');
        if (nul >= 0) name = name[..nul];
        return (name, Math.Max(0, size), deleted);
    }
}
