using System.Text.Json;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Insights;

public interface ISpaceTrendService
{
    /// <summary>Records the current free space of each drive (at most one snapshot per drive per day is kept).</summary>
    void Record(IEnumerable<DriveModel> drives, DateTime now);
    IReadOnlyList<SpaceSnapshot> GetHistory(string drive, int days, DateTime now);
    SpaceForecast? Forecast(string drive, DateTime now, int days = 30);
}

public sealed class SpaceTrendService : ISpaceTrendService
{
    private const int KeepDays = 400;
    private static readonly TimeSpan PersistInterval = TimeSpan.FromMinutes(30);

    private readonly object _gate = new();
    private readonly string _file;
    private readonly ILogService _log;
    private List<SpaceSnapshot> _snapshots;
    private DateTime _lastPersist = DateTime.MinValue;

    public SpaceTrendService(ILogService log, ISettingsService settings)
        : this(log, Path.Combine(settings.DataFolder, "space-history.json"))
    {
    }

    internal SpaceTrendService(ILogService log, string file)
    {
        _log = log;
        _file = file;
        _snapshots = Load();
    }

    public void Record(IEnumerable<DriveModel> drives, DateTime now)
    {
        var changedDay = false;
        lock (_gate)
        {
            foreach (var d in drives.Where(d => d.TotalBytes > 0))
            {
                var drive = Key(d.RootPath);
                var index = _snapshots.FindIndex(s => s.Drive == drive && s.Date.Date == now.Date);
                var snapshot = new SpaceSnapshot(now, drive, d.FreeBytes, d.TotalBytes);
                if (index >= 0) _snapshots[index] = snapshot; // keep the latest reading of the day
                else
                {
                    _snapshots.Add(snapshot);
                    changedDay = true;
                }
            }

            var cutoff = now.Date.AddDays(-KeepDays);
            _snapshots.RemoveAll(s => s.Date < cutoff);

            if (changedDay || now - _lastPersist > PersistInterval)
            {
                _lastPersist = now;
                Persist();
            }
        }
    }

    public IReadOnlyList<SpaceSnapshot> GetHistory(string drive, int days, DateTime now)
    {
        var key = Key(drive);
        var from = now.Date.AddDays(-days);
        lock (_gate)
            return _snapshots.Where(s => s.Drive == key && s.Date >= from).OrderBy(s => s.Date).ToList();
    }

    public SpaceForecast? Forecast(string drive, DateTime now, int days = 30) => Compute(Key(drive), GetHistory(drive, days, now));

    /// <summary>Least-squares line through (day, free bytes). Needs 3+ points spanning 2+ days.</summary>
    internal static SpaceForecast? Compute(string drive, IReadOnlyList<SpaceSnapshot> points)
    {
        if (points.Count < 3) return null;
        var origin = points[0].Date;
        var xs = points.Select(p => (p.Date - origin).TotalDays).ToArray();
        var span = xs[^1] - xs[0];
        if (span < 2) return null;

        var ys = points.Select(p => (double)p.FreeBytes).ToArray();
        var meanX = xs.Average();
        var meanY = ys.Average();
        double num = 0, den = 0;
        for (var i = 0; i < xs.Length; i++)
        {
            num += (xs[i] - meanX) * (ys[i] - meanY);
            den += (xs[i] - meanX) * (xs[i] - meanX);
        }
        var slope = den == 0 ? 0 : num / den;

        int? daysUntilFull = null;
        var latest = points[^1];
        // Ignore noise: only forecast when losing at least ~50 MB/day.
        if (slope < -50d * ByteSize.MB)
        {
            var days = latest.FreeBytes / -slope;
            daysUntilFull = (int)Math.Clamp(Math.Round(days), 0, 3650);
        }

        return new SpaceForecast(drive, points, slope, daysUntilFull, latest.FreeBytes - points[0].FreeBytes, (int)Math.Round(span));
    }

    private static string Key(string drive) => PathUtil.GetRoot(PathUtil.Normalize(drive));

    private List<SpaceSnapshot> Load()
    {
        try
        {
            if (File.Exists(_file))
                return JsonSerializer.Deserialize<List<SpaceSnapshot>>(File.ReadAllText(_file), JsonSettingsService.JsonOptions) ?? new();
        }
        catch (Exception ex)
        {
            _log.Error("Space history file was unreadable.", ex);
        }
        return new();
    }

    private void Persist()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(_snapshots, JsonSettingsService.JsonOptions));
        }
        catch (Exception ex)
        {
            _log.Error("Failed to save space history.", ex);
        }
    }
}
