using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Protection;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Services.Scanning;

/// <summary>Everything a provider needs to run. Thread-safe.</summary>
public sealed class ScanContext
{
    private readonly IProgress<ScanProgress>? _progress;
    private readonly ProgressThrottle _throttle = new(TimeSpan.FromMilliseconds(90));
    private long _files;
    private long _bytes;
    private int _completed;
    private volatile string? _currentPath;
    private volatile string? _currentCategory;

    public ScanContext(
        IReadOnlyList<string> drives,
        IProtectionService protection,
        AppSettings settings,
        IProgress<ScanProgress>? progress,
        int totalCategories)
    {
        Drives = drives.Select(PathUtil.Normalize).Distinct(PathUtil.Comparer).ToList();
        Protection = protection;
        Settings = settings;
        _progress = progress;
        TotalCategories = Math.Max(1, totalCategories);
        SystemDriveRoot = KnownPaths.SystemDriveRoot;
        IsElevated = ElevationHelper.IsElevated;
        NowUtc = DateTime.UtcNow;
    }

    public IReadOnlyList<string> Drives { get; }
    public IProtectionService Protection { get; }
    public AppSettings Settings { get; }
    public string SystemDriveRoot { get; }
    public bool IsElevated { get; }
    public DateTime NowUtc { get; }
    public int TotalCategories { get; }

    public bool IncludesSystemDrive => Drives.Any(d => d.Equals(SystemDriveRoot, PathUtil.Comparison));

    public void ReportFound(string path, long bytes)
    {
        Interlocked.Increment(ref _files);
        Interlocked.Add(ref _bytes, bytes);
        _currentPath = path;
        Publish(false);
    }

    public void ReportVisiting(string path)
    {
        _currentPath = path;
        Publish(false);
    }

    internal void CategoryStarted(CategoryInfo info)
    {
        _currentCategory = info.Name;
        Publish(true);
    }

    internal void CategoryCompleted()
    {
        Interlocked.Increment(ref _completed);
        Publish(true);
    }

    private void Publish(bool force)
    {
        if (_progress is null) return;
        if (!force && !_throttle.ShouldReport()) return;
        var completed = Volatile.Read(ref _completed);
        _progress.Report(new ScanProgress(
            Math.Min(100, completed * 100d / TotalCategories),
            _currentCategory,
            _currentPath,
            Interlocked.Read(ref _files),
            Interlocked.Read(ref _bytes),
            completed,
            TotalCategories));
    }
}
