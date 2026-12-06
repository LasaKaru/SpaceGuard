using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Services.Drives;
using SpaceGuard.Core.Services.Insights;
using SpaceGuard.Core.Services.Protection;
using SpaceGuard.Core.Services.Reports;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Utilities;
using SpaceGuard.ViewModels.Abstractions;
using SpaceGuard.ViewModels.Infrastructure;
using SpaceGuard.ViewModels.Items;

namespace SpaceGuard.ViewModels.Pages;

public sealed record BreakdownItem(string Name, long Bytes, double Ratio, string Icon);

public sealed partial class DashboardViewModel : ObservableObject, IPageViewModel, IRefreshable,
    IRecipient<ScanCompletedMessage>, IRecipient<CleanCompletedMessage>, IRecipient<ProtectionChangedMessage>
{
    private readonly IDriveService _drives;
    private readonly ISettingsService _settings;
    private readonly IHistoryService _history;
    private readonly IProtectionService _protection;
    private readonly IReportService _reports;
    private readonly IFilePickerService _files;
    private readonly IToastService _toasts;
    private readonly ISystemActionService _system;
    private readonly IMessenger _messenger;
    private readonly ISpaceTrendService _trend;
    private readonly IInsightsService _insights;
    private CancellationTokenSource? _refreshLoop;
    private CancellationTokenSource? _insightsCts;

    public DashboardViewModel(IDriveService drives, ISettingsService settings, IHistoryService history, IProtectionService protection,
        IReportService reports, IFilePickerService files, IToastService toasts, ISystemActionService system, IMessenger messenger,
        ISpaceTrendService trend, IInsightsService insights)
    {
        _trend = trend;
        _insights = insights;
        _drives = drives;
        _settings = settings;
        _history = history;
        _protection = protection;
        _reports = reports;
        _files = files;
        _toasts = toasts;
        _system = system;
        _messenger = messenger;
        messenger.RegisterAll(this);
        _history.Changed += (_, _) => LoadHistory();
    }

    public ObservableCollection<DriveViewModel> Drives { get; } = new();
    public ObservableCollection<HistoryEntry> RecentHistory { get; } = new();
    public ObservableCollection<BreakdownItem> Breakdown { get; } = new();
    public ObservableCollection<Insight> Insights { get; } = new();

    /// <summary>Free space (GB) per day for the system drive, oldest first; drives the sparkline.</summary>
    [ObservableProperty] private IReadOnlyList<double> _trendValues = Array.Empty<double>();
    [ObservableProperty] private bool _hasTrend;
    [ObservableProperty] private string _trendText = "Collecting data…";
    [ObservableProperty] private string _trendDetail = "SpaceGuard records free space once a day. A trend appears after a few days.";
    [ObservableProperty] private bool _trendIsWarning;
    [ObservableProperty] private bool _hasInsights;
    [ObservableProperty] private bool _isLoadingInsights;

    [ObservableProperty] private DriveViewModel? _systemDrive;
    [ObservableProperty] private string _greeting = "Welcome";
    [ObservableProperty] private string _healthMessage = string.Empty;
    [ObservableProperty] private bool _isHealthWarning;
    [ObservableProperty] private string _lastScanText = "Never";
    [ObservableProperty] private long _reclaimableBytes;
    [ObservableProperty] private bool _hasScanned;
    [ObservableProperty] private int _protectedCount;
    [ObservableProperty] private long _totalFreedBytes;
    [ObservableProperty] private bool _hasHistory;
    [ObservableProperty] private bool _hasBreakdown;
    [ObservableProperty] private int _cleanCount;

    public async Task OnNavigatedToAsync()
    {
        Refresh();
        LoadHistory();
        StartRefreshLoop();
        await LoadInsightsAsync();
    }

    public Task RefreshAsync()
    {
        Refresh();
        return Task.CompletedTask;
    }

    private void StartRefreshLoop()
    {
        if (_refreshLoop is not null) return;
        _refreshLoop = new CancellationTokenSource();
        _ = LoopAsync(_refreshLoop.Token);
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
        try
        {
            while (await timer.WaitForNextTickAsync(ct)) Refresh();
        }
        catch (OperationCanceledException)
        {
            // stopped
        }
    }

    [RelayCommand]
    private void Refresh()
    {
        var models = _drives.GetDrives();
        // Update in place so rings animate smoothly instead of being recreated.
        foreach (var gone in Drives.Where(d => models.All(m => !m.RootPath.Equals(d.RootPath, StringComparison.OrdinalIgnoreCase))).ToList())
            Drives.Remove(gone);
        foreach (var model in models)
        {
            var existing = Drives.FirstOrDefault(d => d.RootPath.Equals(model.RootPath, StringComparison.OrdinalIgnoreCase));
            if (existing is null) Drives.Add(new DriveViewModel(model));
            else existing.Model = model;
        }
        SystemDrive = Drives.FirstOrDefault(d => d.IsSystemDrive) ?? Drives.FirstOrDefault();

        var hour = DateTime.Now.Hour;
        Greeting = hour < 5 ? "Working late" : hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";

        if (SystemDrive is null)
        {
            HealthMessage = "No drives detected.";
            IsHealthWarning = true;
        }
        else if (SystemDrive.IsCritical)
        {
            HealthMessage = $"{SystemDrive.Name} is almost full. Run a scan to free space safely.";
            IsHealthWarning = true;
        }
        else if (SystemDrive.IsLow)
        {
            HealthMessage = $"{SystemDrive.Name} is getting full — a quick scan is a good idea.";
            IsHealthWarning = true;
        }
        else
        {
            HealthMessage = $"{SystemDrive.Name} has plenty of room. Your developer folders are protected.";
            IsHealthWarning = false;
        }

        var s = _settings.Current;
        LastScanText = Format.Relative(s.LastScan);
        HasScanned = s.LastScan is not null;
        ReclaimableBytes = s.LastScanReclaimableBytes;
        ProtectedCount = _protection.ActiveRuleCount + s.NeverClean.Count;

        UpdateTrend(models);
    }

    private void UpdateTrend(IReadOnlyList<DriveModel> models)
    {
        var now = DateTime.Now;
        try
        {
            _trend.Record(models, now);
        }
        catch (Exception)
        {
            // Trend tracking is best effort.
        }
        if (SystemDrive is null) return;

        var history = _trend.GetHistory(SystemDrive.RootPath, 30, now);
        TrendValues = history.Select(h => h.FreeBytes / (double)ByteSize.GB).ToList();
        var forecast = _trend.Forecast(SystemDrive.RootPath, now);
        HasTrend = forecast is not null;
        TrendIsWarning = forecast?.DaysUntilFull is <= 30;
        if (forecast is null)
        {
            TrendText = "Collecting data…";
            TrendDetail = "SpaceGuard records free space once a day. A trend appears after a few days.";
            return;
        }

        var perDay = forecast.BytesPerDay;
        TrendText = Math.Abs(perDay) < 50 * ByteSize.MB
            ? "Stable"
            : perDay < 0 ? $"Losing ~{ByteSize.Format(-perDay)} a day" : $"Gaining ~{ByteSize.Format(perDay)} a day";
        var change = forecast.Change;
        var changeText = change == 0 ? "no change" : change < 0 ? $"{ByteSize.Format(-change)} less free space" : $"{ByteSize.Format(change)} more free space";
        TrendDetail = forecast.DaysUntilFull is { } days
            ? $"{changeText} in {forecast.DaysCovered} days. At this rate {SystemDrive.Name} is full in ~{days} days."
            : $"{changeText} over the last {forecast.DaysCovered} days.";
    }

    [RelayCommand]
    private async Task LoadInsightsAsync()
    {
        _insightsCts?.Cancel();
        var cts = _insightsCts = new CancellationTokenSource();
        IsLoadingInsights = true;
        try
        {
            var list = await _insights.GetInsightsAsync(cts.Token);
            if (cts.IsCancellationRequested) return;
            Insights.Clear();
            foreach (var i in list.Take(5)) Insights.Add(i);
            HasInsights = Insights.Count > 0;
        }
        catch (OperationCanceledException)
        {
            // superseded
        }
        catch (Exception)
        {
            HasInsights = Insights.Count > 0;
        }
        finally
        {
            if (ReferenceEquals(_insightsCts, cts)) IsLoadingInsights = false;
        }
    }

    [RelayCommand]
    private void RunInsight(Insight? insight)
    {
        if (insight is null) return;
        switch (insight.Action)
        {
            case InsightAction.QuickScan: QuickScan(); break;
            case InsightAction.DeepScan: DeepScan(); break;
            case InsightAction.OpenSmartClean: Navigate(PageKey.SmartClean); break;
            case InsightAction.OpenLargeFiles: Navigate(PageKey.LargeFiles); break;
            case InsightAction.OpenDuplicates: Navigate(PageKey.Duplicates); break;
            case InsightAction.OpenApps: Navigate(PageKey.Apps); break;
            case InsightAction.OpenOptimize: Navigate(PageKey.Optimize); break;
            case InsightAction.OpenSafety: Navigate(PageKey.Safety); break;
            case InsightAction.OpenSettings: Navigate(PageKey.Settings); break;
            case InsightAction.OpenFolder when !string.IsNullOrEmpty(insight.Target): _system.OpenInExplorer(insight.Target); break;
        }
    }

    [RelayCommand]
    private void DismissInsight(Insight? insight)
    {
        if (insight is null) return;
        Insights.Remove(insight);
        HasInsights = Insights.Count > 0;
    }

    private void LoadHistory()
    {
        RecentHistory.Clear();
        var entries = _history.Entries;
        foreach (var e in entries.Take(6)) RecentHistory.Add(e);
        HasHistory = RecentHistory.Count > 0;
        TotalFreedBytes = _history.TotalFreedBytes;
        CleanCount = entries.Count(e => !e.DryRun);
    }

    public void Receive(ScanCompletedMessage message)
    {
        Breakdown.Clear();
        var total = Math.Max(1, message.Result.TotalBytes);
        foreach (var c in message.Result.Categories.Where(c => c.TotalBytes > 0).Take(6))
            Breakdown.Add(new BreakdownItem(c.Category.Name, c.TotalBytes, c.TotalBytes / (double)total, c.Category.Icon));
        HasBreakdown = Breakdown.Count > 0;
        Refresh();
        _ = LoadInsightsAsync();
    }

    public void Receive(CleanCompletedMessage message)
    {
        Refresh();
        LoadHistory();
        _ = LoadInsightsAsync();
    }

    public void Receive(ProtectionChangedMessage message) => Refresh();

    [RelayCommand]
    private void QuickScan()
    {
        _messenger.Send(new NavigateMessage(PageKey.SmartClean));
        _messenger.Send(new StartScanMessage(ScanMode.Quick));
    }

    [RelayCommand]
    private void DeepScan()
    {
        _messenger.Send(new NavigateMessage(PageKey.SmartClean));
        _messenger.Send(new StartScanMessage(ScanMode.Deep));
    }

    [RelayCommand]
    private void Navigate(PageKey page) => _messenger.Send(new NavigateMessage(page));

    [RelayCommand]
    private void OpenDrive(DriveViewModel? drive)
    {
        if (drive is not null) _system.OpenInExplorer(drive.RootPath);
    }

    [RelayCommand]
    private void ExportHistory()
    {
        var path = _files.SaveFile("Export cleaning history", "CSV spreadsheet (*.csv)|*.csv", $"SpaceGuard history {DateTime.Now:yyyy-MM-dd}.csv");
        if (path is null) return;
        try
        {
            _reports.ExportHistory(_history.Entries, path);
            _toasts.Show("History exported.", NotificationKind.Success);
        }
        catch (Exception ex)
        {
            _toasts.Show($"Couldn't export: {ex.Message}", NotificationKind.Error);
        }
    }
}
