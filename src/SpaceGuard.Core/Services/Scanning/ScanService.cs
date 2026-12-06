using System.Collections.Concurrent;
using System.Diagnostics;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Protection;
using SpaceGuard.Core.Services.Settings;

namespace SpaceGuard.Core.Services.Scanning;

public interface IScanService
{
    IReadOnlyList<CategoryInfo> Categories { get; }
    Task<ScanResult> ScanAsync(ScanOptions options, IProgress<ScanProgress>? progress, CancellationToken ct);
}

public sealed class ScanService : IScanService
{
    private readonly IReadOnlyList<IScanProvider> _providers;
    private readonly IProtectionService _protection;
    private readonly ISettingsService _settings;
    private readonly ILogService _log;

    public ScanService(IEnumerable<IScanProvider> providers, IProtectionService protection, ISettingsService settings, ILogService log)
    {
        _providers = providers.OrderBy(p => p.Info.Order).ToList();
        _protection = protection;
        _settings = settings;
        _log = log;
    }

    public IReadOnlyList<CategoryInfo> Categories => _providers.Select(p => p.Info).ToList();

    public async Task<ScanResult> ScanAsync(ScanOptions options, IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var settingsSnapshot = _settings.Current;
        var selected = _providers.Where(p => Include(p.Info, options, settingsSnapshot)).ToList();

        // Pre-filter with a throw-away context to get an accurate category total for progress.
        var probe = new ScanContext(options.Drives, _protection, settingsSnapshot, null, 1);
        selected = selected.Where(p => SafeApplies(p, probe)).ToList();

        var context = new ScanContext(options.Drives, _protection, settingsSnapshot, progress, selected.Count);
        var results = new ConcurrentBag<CategoryScanResult>();
        _log.Info($"Scan started ({options.Mode}) on {string.Join(", ", context.Drives)} with {selected.Count} categories.");

        await Parallel.ForEachAsync(
            selected,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 2, 4), CancellationToken = ct },
            async (provider, token) =>
            {
                context.CategoryStarted(provider.Info);
                try
                {
                    var result = await Task.Run(() => provider.ScanAsync(context, token), token).ConfigureAwait(false);
                    results.Add(result);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _log.Error($"Category {provider.Info.Id} failed.", ex);
                    results.Add(new CategoryScanResult { Category = provider.Info, Error = ex.Message });
                }
                finally
                {
                    context.CategoryCompleted();
                }
            }).ConfigureAwait(false);

        sw.Stop();
        var ordered = results
            .OrderByDescending(r => r.TotalBytes)
            .ThenBy(r => r.Category.Order)
            .ToList();
        _log.Info($"Scan finished in {sw.Elapsed.TotalSeconds:0.0}s: {ordered.Sum(r => r.ItemCount)} items, {ordered.Sum(r => r.TotalBytes)} bytes.");

        return new ScanResult
        {
            Categories = ordered,
            Drives = context.Drives,
            Duration = sw.Elapsed,
            Mode = options.Mode,
            CompletedAt = DateTime.Now,
        };
    }

    private static bool Include(CategoryInfo info, ScanOptions options, AppSettings settings)
    {
        if (options.CategoryIds.Count > 0) return options.CategoryIds.Contains(info.Id);
        if (settings.DisabledCategories.Contains(info.Id)) return false;
        return options.Mode switch
        {
            ScanMode.Quick => info.IncludedInQuickScan && info.Risk == RiskLevel.Safe,
            _ => true,
        };
    }

    private bool SafeApplies(IScanProvider provider, ScanContext ctx)
    {
        try { return provider.AppliesTo(ctx); }
        catch (Exception ex)
        {
            _log.Warn($"Category {provider.Info.Id} AppliesTo failed: {ex.Message}");
            return false;
        }
    }
}
