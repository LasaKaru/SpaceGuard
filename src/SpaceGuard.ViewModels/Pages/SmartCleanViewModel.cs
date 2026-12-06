using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Services.Drives;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Reports;
using SpaceGuard.Core.Services.Scanning;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Utilities;
using SpaceGuard.ViewModels.Abstractions;
using SpaceGuard.ViewModels.Dialogs;
using SpaceGuard.ViewModels.Infrastructure;
using SpaceGuard.ViewModels.Items;

namespace SpaceGuard.ViewModels.Pages;

public enum ScanPhase
{
    Setup,
    Scanning,
    Results,
    Cleaning,
    Completed,
}

public sealed partial class SmartCleanViewModel : ObservableObject, IPageViewModel, IRefreshable, ISelectionHost, IRecipient<StartScanMessage>
{
    private readonly IScanService _scan;
    private readonly ICleaningService _cleaning;
    private readonly IDriveService _drives;
    private readonly ISettingsService _settings;
    private readonly IHistoryService _history;
    private readonly IDialogService _dialogs;
    private readonly ICleaningGuard _guard;
    private readonly IReportService _reports;
    private readonly IFilePickerService _files;
    private readonly ISystemActionService _system;
    private readonly IToastService _toasts;
    private readonly INotificationService _notifications;
    private readonly IAppShell _shell;
    private readonly ILogService _log;
    private ScanMode _pendingMode = ScanMode.Custom;
    private ScanResult? _lastScan;
    private CleanResult? _lastClean;
    private bool _initialized;

    public SmartCleanViewModel(
        IScanService scan, ICleaningService cleaning, IDriveService drives, ISettingsService settings, IHistoryService history,
        IDialogService dialogs, ICleaningGuard guard, IReportService reports, IFilePickerService files, ISystemActionService system,
        IToastService toasts, INotificationService notifications, IAppShell shell, ILogService log, IMessenger messenger)
    {
        _scan = scan;
        _cleaning = cleaning;
        _drives = drives;
        _settings = settings;
        _history = history;
        _dialogs = dialogs;
        _guard = guard;
        _reports = reports;
        _files = files;
        _system = system;
        _toasts = toasts;
        _notifications = notifications;
        _shell = shell;
        _log = log;
        messenger.Register(this);
        Messenger = messenger;

        var disabled = settings.Current.DisabledCategories;
        foreach (var info in scan.Categories)
            CategoryOptions.Add(new CategoryOptionViewModel(info, !disabled.Contains(info.Id), OnCategoryOptionChanged));
    }

    private IMessenger Messenger { get; }

    public ObservableCollection<DriveViewModel> Drives { get; } = new();
    public ObservableCollection<CategoryOptionViewModel> CategoryOptions { get; } = new();
    public ObservableCollection<CategoryResultViewModel> Results { get; } = new();
    public ObservableCollection<string> CleanCategories { get; } = new();

    public bool IsElevated => _shell.IsElevated;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSetup), nameof(IsScanning), nameof(IsResults), nameof(IsCleaning), nameof(IsCompleted), nameof(IsBusy), nameof(HasNoResults))]
    [NotifyCanExecuteChangedFor(nameof(CleanSelectedCommand))]
    private ScanPhase _phase = ScanPhase.Setup;

    public bool IsSetup => Phase == ScanPhase.Setup;
    public bool IsScanning => Phase == ScanPhase.Scanning;
    public bool IsResults => Phase == ScanPhase.Results;
    public bool IsCleaning => Phase == ScanPhase.Cleaning;
    public bool IsCompleted => Phase == ScanPhase.Completed;
    public bool IsBusy => Phase is ScanPhase.Scanning or ScanPhase.Cleaning;
    public bool HasNoResults => Phase == ScanPhase.Results && Results.Count == 0;

    // Scan progress
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string? _progressCategory;
    [ObservableProperty] private string? _progressPath;
    [ObservableProperty] private long _progressBytes;
    [ObservableProperty] private long _progressFiles;
    [ObservableProperty] private string _progressStep = string.Empty;

    // Clean progress
    [ObservableProperty] private double _cleanPercent;
    [ObservableProperty] private long _cleanFreedBytes;
    [ObservableProperty] private string? _cleanPath;
    [ObservableProperty] private string _cleanStep = string.Empty;

    // Selection
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CleanSelectedCommand))]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(SelectionText))]
    private int _selectedCount;

    [ObservableProperty] private long _selectedBytes;
    [ObservableProperty] private long _totalBytes;
    [ObservableProperty] private int _totalItems;
    [ObservableProperty] private string _resultsSubtitle = string.Empty;

    public bool HasSelection => SelectedCount > 0;
    public string SelectionText => SelectedCount == 0 ? "Nothing selected" : $"{Format.Plural(SelectedCount, "item")} selected";

    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private CleanSummaryViewModel? _summary;
    [ObservableProperty] private bool _celebrate;
    [ObservableProperty] private bool _isDryRun;

    public async Task OnNavigatedToAsync()
    {
        IsDryRun = _settings.Current.DryRunMode;
        if (!_initialized)
        {
            _initialized = true;
            LoadDrives();
        }
        await Task.CompletedTask;
    }

    public Task RefreshAsync()
    {
        if (!IsBusy) ScanCommand.Execute(null);
        return Task.CompletedTask;
    }

    private void LoadDrives()
    {
        var defaults = _settings.Current.DefaultDrives;
        Drives.Clear();
        foreach (var d in _drives.GetDrives())
        {
            var selected = defaults.Count > 0
                ? defaults.Contains(d.RootPath, StringComparer.OrdinalIgnoreCase)
                : d.IsSystemDrive;
            Drives.Add(new DriveViewModel(d, selected));
        }
        if (Drives.Count > 0 && !Drives.Any(d => d.IsSelected)) Drives[0].IsSelected = true;
    }

    public void Receive(StartScanMessage message)
    {
        if (IsBusy) return;
        if (!_initialized) { _initialized = true; LoadDrives(); }
        _pendingMode = message.Mode;
        ScanCommand.Execute(null);
    }

    private void OnCategoryOptionChanged(CategoryOptionViewModel option) =>
        _settings.Update(s =>
        {
            s.DisabledCategories.Remove(option.Info.Id);
            if (!option.IsEnabled) s.DisabledCategories.Add(option.Info.Id);
        });

    [RelayCommand]
    private void QuickScan()
    {
        if (IsBusy) return;
        _pendingMode = ScanMode.Quick;
        ScanCommand.Execute(null);
    }

    [RelayCommand]
    private void DeepScan()
    {
        if (IsBusy) return;
        _pendingMode = ScanMode.Deep;
        ScanCommand.Execute(null);
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ScanAsync(CancellationToken ct)
    {
        var mode = _pendingMode;
        _pendingMode = ScanMode.Custom;
        if (Drives.Count == 0) LoadDrives();

        IReadOnlyList<string> drives = mode switch
        {
            ScanMode.Quick => Drives.Where(d => d.IsSystemDrive).Select(d => d.RootPath).DefaultIfEmpty(KnownPaths.SystemDriveRoot).ToList(),
            ScanMode.Deep => Drives.Select(d => d.RootPath).ToList(),
            _ => Drives.Where(d => d.IsSelected).Select(d => d.RootPath).ToList(),
        };
        if (drives.Count == 0)
        {
            _toasts.Show("Select at least one drive to scan.", NotificationKind.Warning);
            return;
        }

        IReadOnlyCollection<string> categories = mode switch
        {
            ScanMode.Custom => CategoryOptions.Where(c => c.IsEnabled).Select(c => c.Info.Id).ToList(),
            _ => Array.Empty<string>(),
        };
        if (mode == ScanMode.Custom && categories.Count == 0)
        {
            _toasts.Show("Turn on at least one category to scan.", NotificationKind.Warning);
            return;
        }

        Phase = ScanPhase.Scanning;
        Results.Clear();
        CleanCategories.Clear();
        SearchText = string.Empty;
        ProgressPercent = 0;
        ProgressBytes = 0;
        ProgressFiles = 0;
        ProgressPath = null;
        ProgressCategory = "Preparing…";
        ProgressStep = mode switch
        {
            ScanMode.Quick => "Quick Safe Scan",
            ScanMode.Deep => "Deep Scan",
            _ => "Scanning",
        } + " · " + string.Join(", ", drives.Select(d => d.TrimEnd('\\')));

        var progress = new Progress<ScanProgress>(p =>
        {
            ProgressPercent = p.Percent;
            ProgressCategory = p.CurrentCategory;
            ProgressPath = p.CurrentPath is null ? null : PathUtil.Compact(p.CurrentPath, 90);
            ProgressBytes = p.BytesFound;
            ProgressFiles = p.FilesFound;
        });

        try
        {
            var result = await _scan.ScanAsync(new ScanOptions { Drives = drives, CategoryIds = categories, Mode = mode }, progress, ct);
            _lastScan = result;
            ProgressPercent = 100;
            BuildResults(result);
            _settings.Update(s =>
            {
                s.LastScan = DateTime.Now;
                s.LastScanReclaimableBytes = result.TotalBytes;
            });
            Messenger.Send(new ScanCompletedMessage(result));
            Phase = ScanPhase.Results;
        }
        catch (OperationCanceledException)
        {
            Phase = _lastScan is null ? ScanPhase.Setup : ScanPhase.Results;
            if (_lastScan is not null) BuildResults(_lastScan);
            _toasts.Show("Scan cancelled. Nothing was changed.");
        }
        catch (Exception ex)
        {
            _log.Error("Scan failed.", ex);
            Phase = ScanPhase.Setup;
            await _dialogs.ShowMessageAsync("Scan failed", "Something went wrong while scanning. Nothing was changed.", MessageKind.Error, ex.Message);
        }
    }

    private void BuildResults(ScanResult result)
    {
        Results.Clear();
        CleanCategories.Clear();
        foreach (var category in result.Categories)
        {
            if (category.Items.Count == 0)
            {
                CleanCategories.Add(category.Category.Name);
                continue;
            }
            var preselect = category.Category.SelectedByDefault && (!category.Category.RequiresAdmin || IsElevated);
            Results.Add(new CategoryResultViewModel(category, this, preselect, IsElevated));
        }

        ResultsSubtitle = $"Scanned {string.Join(", ", result.Drives.Select(d => d.TrimEnd('\\')))} in {Format.Duration(result.Duration)} · " +
                          $"{Format.Plural(Results.Count, "category", "categories")} with reclaimable space";
        RecalculateSelection();
        OnPropertyChanged(nameof(HasNoResults));
    }

    public void RecalculateSelection()
    {
        long selected = 0, total = 0;
        int count = 0, items = 0;
        foreach (var c in Results)
        {
            selected += c.SelectedBytes;
            count += c.SelectedCount;
            total += c.TotalBytes;
            items += c.ItemCount;
        }
        SelectedBytes = selected;
        SelectedCount = count;
        TotalBytes = total;
        TotalItems = items;
    }

    partial void OnSearchTextChanged(string value)
    {
        foreach (var c in Results) c.ApplyFilter(value);
    }

    [RelayCommand]
    private void SelectRecommended()
    {
        foreach (var c in Results)
            c.SetAll(c.Info.SelectedByDefault && c.Info.Risk == RiskLevel.Safe && !c.NeedsAdmin);
    }

    [RelayCommand]
    private void SelectNone()
    {
        foreach (var c in Results) c.SetAll(false);
    }

    [RelayCommand]
    private void ExpandAll()
    {
        var expand = Results.Any(r => !r.IsExpanded);
        foreach (var c in Results) c.IsExpanded = expand;
    }

    private bool CanClean() => SelectedCount > 0 && Phase == ScanPhase.Results;

    [RelayCommand(CanExecute = nameof(CanClean), IncludeCancelCommand = true)]
    private async Task CleanSelectedAsync(CancellationToken ct)
    {
        var selected = Results.SelectMany(c => c.SelectedItems.Select(i => (Category: c, Item: i))).ToList();
        if (selected.Count == 0) return;

        var s = _settings.Current;
        var mode = s.UseRecycleBinForSystemCleanup ? DeleteMode.RecycleBin : DeleteMode.Permanent;
        var groups = selected.GroupBy(x => x.Category).ToList();
        var lines = groups
            .Select(g => new ConfirmationLine(g.Key.Name, g.Count(), g.Sum(x => x.Item.Size), g.Key.Risk, g.Key.Icon, g.Any(x => x.Item.IsEstimate)))
            .OrderByDescending(l => l.Bytes)
            .ToList();
        var warnings = groups.Select(g => g.Key.Warning).Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w!).ToList();
        if (groups.Any(g => g.Key.NeedsAdmin))
            warnings.Add("Some selected categories need administrator rights. Items SpaceGuard can't access will be skipped.");
        if (groups.Any(g => g.Key.Info.Group == CategoryGroup.Browsers))
            warnings.Add("Close your browsers first for the best result — cache files in use are skipped.");
        if (groups.Any(g => g.Key.Info.Group == CategoryGroup.Privacy))
            warnings.Add("Browser traces are removed for good. Saved passwords, bookmarks and autofill are never touched.");

        var total = selected.Sum(x => x.Item.Size);
        var request = new ConfirmationRequest
        {
            Title = s.DryRunMode ? "Simulate cleaning?" : "Ready to clean?",
            Message = $"SpaceGuard will remove exactly the {Format.Plural(selected.Count, "item")} you selected. Protected folders are re-checked before every deletion.",
            Lines = lines,
            TotalBytes = total,
            TotalItems = selected.Count,
            Warnings = warnings,
            RequireAcknowledgement = groups.Any(g => g.Key.IsAdvanced),
            AcknowledgementText = "I understand the advanced items above can't be undone.",
            ConfirmText = s.DryRunMode ? "Run simulation" : $"Clean {ByteSize.Format(total)}",
            IsDryRun = s.DryRunMode,
            ModeDescription = _guard.DescribeMode(mode, s.DryRunMode),
        };

        if (!await _dialogs.ConfirmAsync(request)) return;
        if (!await _guard.AuthorizeAsync()) return;

        Phase = ScanPhase.Cleaning;
        CleanPercent = 0;
        CleanFreedBytes = 0;
        CleanStep = s.DryRunMode ? "Simulating…" : "Cleaning…";
        var progress = new Progress<CleanProgress>(p =>
        {
            CleanPercent = p.Percent;
            CleanFreedBytes = p.FreedBytes;
            CleanPath = p.CurrentPath is null ? null : PathUtil.Compact(p.CurrentPath, 90);
            CleanStep = $"{p.Processed:N0} of {p.Total:N0}";
        });

        CleanResult result;
        try
        {
            var options = new CleanOptions
            {
                Mode = mode,
                DryRun = s.DryRunMode,
                PruneRoots = groups.SelectMany(g => g.Key.Result.PruneRoots).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            };
            result = await _cleaning.CleanAsync(selected.Select(x => x.Item.Model).ToList(), options, progress, ct);
        }
        catch (Exception ex)
        {
            _log.Error("Cleaning failed.", ex);
            Phase = ScanPhase.Results;
            await _dialogs.ShowMessageAsync("Cleaning failed", "Something went wrong. Items that were already removed are listed in the log.", MessageKind.Error, ex.Message);
            return;
        }

        _lastClean = result;
        await ApplyOutcomesAsync(selected.Select(x => x.Item).ToList(), result);

        _history.Add(new HistoryEntry
        {
            FreedBytes = result.FreedBytes,
            ItemsRemoved = result.RemovedCount,
            ItemsFailed = result.FailedCount,
            Kind = "Smart Clean",
            Drives = string.Join(", ", _lastScan?.Drives.Select(d => d.TrimEnd('\\')) ?? Array.Empty<string>()),
            DryRun = result.DryRun,
            DurationSeconds = result.Duration.TotalSeconds,
        });
        _settings.Update(x => x.LastScanReclaimableBytes = TotalBytes);
        Messenger.Send(new CleanCompletedMessage(result.FreedBytes));

        Summary = new CleanSummaryViewModel(result);
        Phase = ScanPhase.Completed;
        Celebrate = false;
        Celebrate = result.FreedBytes > 0 && !result.DryRun && s.Animations == AnimationLevel.Full;

        if (!_shell.IsWindowVisible && s.Notifications.OnCleanComplete)
            _notifications.Notify("Cleaning complete", $"{ByteSize.Format(result.FreedBytes)} freed.", NotificationKind.Success);
    }

    private async Task ApplyOutcomesAsync(IReadOnlyList<ScanItemViewModel> selected, CleanResult result)
    {
        if (result.DryRun) return;
        var byModel = selected.ToDictionary(v => v.Model);
        var removed = new HashSet<ScanItemViewModel>();
        foreach (var outcome in result.Outcomes.Where(o => o.Status == ItemStatus.Removed))
            if (byModel.TryGetValue(outcome.Item, out var item)) removed.Add(item);

        foreach (var vm in removed) vm.IsRemoving = true;
        if (_settings.Current.Animations != AnimationLevel.Off && removed.Count > 0) await Task.Delay(420);

        foreach (var category in Results.ToList())
        {
            category.RemoveItems(removed, SearchText);
            if (category.ItemCount == 0)
            {
                Results.Remove(category);
                CleanCategories.Add(category.Name);
            }
        }
        RecalculateSelection();
    }

    [RelayCommand]
    private void BackToResults()
    {
        Celebrate = false;
        Phase = Results.Count > 0 ? ScanPhase.Results : ScanPhase.Setup;
        OnPropertyChanged(nameof(HasNoResults));
    }

    [RelayCommand]
    private void NewScan()
    {
        Celebrate = false;
        Phase = ScanPhase.Setup;
        LoadDrives();
    }

    [RelayCommand]
    private void OpenLocation(ScanItemViewModel? item)
    {
        if (item is not null) _system.OpenInExplorer(item.Path);
    }

    [RelayCommand]
    private void NeverClean(ScanItemViewModel? item)
    {
        if (item is null) return;
        _settings.Update(s =>
        {
            if (!s.NeverClean.Contains(item.Path, StringComparer.OrdinalIgnoreCase)) s.NeverClean.Add(item.Path);
        });
        foreach (var c in Results.Where(c => c.AllItems.Contains(item)).ToList())
        {
            c.RemoveItems(new HashSet<ScanItemViewModel> { item }, SearchText);
            if (c.ItemCount == 0) Results.Remove(c);
        }
        RecalculateSelection();
        Messenger.Send(new ProtectionChangedMessage());
        _toasts.Show($"\"{item.Name}\" added to your Never-Clean list.", NotificationKind.Success);
    }

    [RelayCommand]
    private void ExportReport()
    {
        if (_lastScan is null) return;
        var path = _files.SaveFile("Export scan report", "HTML report (*.html)|*.html|CSV spreadsheet (*.csv)|*.csv", $"SpaceGuard scan {DateTime.Now:yyyy-MM-dd HHmm}.html");
        if (path is null) return;
        try
        {
            _reports.ExportScan(_lastScan, path);
            _toasts.Show("Report exported.", NotificationKind.Success);
            _system.OpenUri(path);
        }
        catch (Exception ex)
        {
            _toasts.Show($"Couldn't export the report: {ex.Message}", NotificationKind.Error);
        }
    }

    [RelayCommand]
    private void ExportCleanReport()
    {
        if (_lastClean is null) return;
        var path = _files.SaveFile("Export cleaning report", "HTML report (*.html)|*.html|CSV spreadsheet (*.csv)|*.csv", $"SpaceGuard clean {DateTime.Now:yyyy-MM-dd HHmm}.html");
        if (path is null) return;
        try
        {
            _reports.ExportClean(_lastClean, path);
            _toasts.Show("Report exported.", NotificationKind.Success);
        }
        catch (Exception ex)
        {
            _toasts.Show($"Couldn't export the report: {ex.Message}", NotificationKind.Error);
        }
    }

    [RelayCommand]
    private void RestartAsAdmin() => _shell.RestartElevated();

    [RelayCommand]
    private void OpenDiskCleanup() => _system.LaunchDiskCleanup();
}
