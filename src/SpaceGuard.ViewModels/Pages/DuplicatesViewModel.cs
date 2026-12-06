using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Services.Drives;
using SpaceGuard.Core.Services.Duplicates;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Reports;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Utilities;
using SpaceGuard.ViewModels.Abstractions;
using SpaceGuard.ViewModels.Dialogs;
using SpaceGuard.ViewModels.Infrastructure;
using SpaceGuard.ViewModels.Items;

namespace SpaceGuard.ViewModels.Pages;

public sealed partial class DuplicateFileViewModel : ObservableObject
{
    private readonly DuplicateGroupViewModel _group;
    private bool _isSelected;

    public DuplicateFileViewModel(DuplicateFile model, DuplicateGroupViewModel group)
    {
        Model = model;
        _group = group;
    }

    public DuplicateFile Model { get; }
    public string Path => Model.Path;
    public string Name => PathUtil.GetFileName(Model.Path);
    public string Folder => PathUtil.GetDirectory(Model.Path);
    public DateTime Modified => Model.LastModifiedUtc.ToLocalTime();
    public string Drive => PathUtil.GetRoot(Model.Path).TrimEnd('\\');

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (value && _group.Files.Count(f => f.IsSelected) >= _group.Files.Count - 1)
            {
                // Always keep at least one copy.
                _group.Owner.WarnKeepOne();
                OnPropertyChanged();
                return;
            }
            if (SetProperty(ref _isSelected, value))
            {
                OnPropertyChanged(nameof(IsKept));
                _group.OnSelectionChanged();
            }
        }
    }

    public bool IsKept => !_isSelected;

    [ObservableProperty] private bool _isRemoving;

    internal void SetSelectedSilently(bool value)
    {
        if (_isSelected == value) return;
        _isSelected = value;
        OnPropertyChanged(nameof(IsSelected));
        OnPropertyChanged(nameof(IsKept));
    }

    [RelayCommand]
    private void KeepOnlyThis() => _group.KeepOnly(this);
}

public sealed partial class DuplicateGroupViewModel : ObservableObject
{
    public DuplicateGroupViewModel(DuplicateGroup model, DuplicatesViewModel owner)
    {
        Model = model;
        Owner = owner;
        Files = new ObservableCollection<DuplicateFileViewModel>(model.Files.Select(f => new DuplicateFileViewModel(f, this)));
    }

    public DuplicateGroup Model { get; }
    public DuplicatesViewModel Owner { get; }
    public ObservableCollection<DuplicateFileViewModel> Files { get; }
    public long FileSize => Model.FileSize;
    public long WastedBytes => Model.FileSize * Math.Max(0, Files.Count - 1);
    public FileKind Kind => Model.Kind;
    public string KindText => Kind.ToString();
    public bool IsImage => FileTypeClassifier.IsPreviewableImage(Files.FirstOrDefault()?.Path ?? string.Empty);
    public string PreviewPath => Files.FirstOrDefault()?.Path ?? string.Empty;
    public string Title => Files.FirstOrDefault()?.Name ?? "Duplicate";
    public string Subtitle => $"{Files.Count} copies · {ByteSize.Format(FileSize)} each";
    public long SelectedBytes => Files.Count(f => f.IsSelected) * FileSize;
    public int SelectedCount => Files.Count(f => f.IsSelected);

    [ObservableProperty] private bool _isExpanded = true;

    internal void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(SelectedCount));
        Owner.RecalculateSelection();
    }

    internal void KeepOnly(DuplicateFileViewModel keep)
    {
        foreach (var f in Files) f.SetSelectedSilently(!ReferenceEquals(f, keep));
        OnSelectionChanged();
    }

    internal void ApplyStrategy(string strategy)
    {
        if (Files.Count < 2) return;
        DuplicateFileViewModel keep = strategy switch
        {
            "newest" => Files.MaxBy(f => f.Model.LastModifiedUtc)!,
            "oldest" => Files.MinBy(f => f.Model.CreatedUtc == DateTime.MinValue ? f.Model.LastModifiedUtc : f.Model.CreatedUtc)!,
            "shortest" => Files.MinBy(f => f.Path.Length)!,
            _ => Files[0],
        };
        if (strategy == "none")
        {
            foreach (var f in Files) f.SetSelectedSilently(false);
            OnSelectionChanged();
            return;
        }
        KeepOnly(keep);
    }

    public bool Matches(string text) => Files.Any(f => f.Path.Contains(text, StringComparison.OrdinalIgnoreCase));
}

public sealed partial class DuplicatesViewModel : ObservableObject, IPageViewModel, IRefreshable
{
    private readonly IDuplicateFinderService _finder;
    private readonly ICleaningService _cleaning;
    private readonly IDriveService _drives;
    private readonly ISettingsService _settings;
    private readonly IHistoryService _history;
    private readonly IDialogService _dialogs;
    private readonly ICleaningGuard _guard;
    private readonly IFilePickerService _files;
    private readonly ISystemActionService _system;
    private readonly IReportService _reports;
    private readonly IToastService _toasts;
    private readonly ILogService _log;
    private List<DuplicateGroupViewModel> _all = new();
    private bool _initialized;

    public DuplicatesViewModel(IDuplicateFinderService finder, ICleaningService cleaning, IDriveService drives, ISettingsService settings,
        IHistoryService history, IDialogService dialogs, ICleaningGuard guard, IFilePickerService files, ISystemActionService system,
        IReportService reports, IToastService toasts, ILogService log)
    {
        _finder = finder;
        _cleaning = cleaning;
        _drives = drives;
        _settings = settings;
        _history = history;
        _dialogs = dialogs;
        _guard = guard;
        _files = files;
        _system = system;
        _reports = reports;
        _toasts = toasts;
        _log = log;
    }

    public ObservableCollection<DriveViewModel> Drives { get; } = new();
    public ObservableCollection<string> CustomFolders { get; } = new();
    public ObservableCollection<DuplicateGroupViewModel> VisibleGroups { get; } = new();

    public IReadOnlyList<EnumOption<FileKind?>> KindOptions { get; } = new List<EnumOption<FileKind?>>
    {
        new(null, "All file types"),
        new(FileKind.Image, "Images"),
        new(FileKind.Video, "Videos"),
        new(FileKind.Audio, "Music & audio"),
        new(FileKind.Document, "Documents"),
        new(FileKind.Archive, "Archives"),
        new(FileKind.DiskImage, "Disk images"),
        new(FileKind.Executable, "Installers & programs"),
    };

    [ObservableProperty] private FileKind? _kindFilter;
    [ObservableProperty] private double _minSizeMb = 1;
    [ObservableProperty] private bool _includeHidden;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSetup), nameof(IsScanning), nameof(IsResults), nameof(IsWorking), nameof(HasNoResults))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand), nameof(MoveSelectedCommand))]
    private ScanPhase _phase = ScanPhase.Setup;

    public bool IsSetup => Phase == ScanPhase.Setup;
    public bool IsScanning => Phase == ScanPhase.Scanning;
    public bool IsResults => Phase == ScanPhase.Results;
    public bool IsWorking => Phase == ScanPhase.Cleaning;
    public bool HasNoResults => Phase == ScanPhase.Results && _all.Count == 0;

    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private bool _progressIndeterminate = true;
    [ObservableProperty] private string _progressText = string.Empty;
    [ObservableProperty] private string? _progressPath;
    [ObservableProperty] private long _filesSeen;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand), nameof(MoveSelectedCommand))]
    private int _selectedCount;

    [ObservableProperty] private long _selectedBytes;
    [ObservableProperty] private long _totalWasted;
    [ObservableProperty] private int _groupCount;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private FileKind? _resultKindFilter;

    public async Task OnNavigatedToAsync()
    {
        if (!_initialized)
        {
            _initialized = true;
            foreach (var d in _drives.GetDrives()) Drives.Add(new DriveViewModel(d, d.IsSystemDrive));
        }
        await Task.CompletedTask;
    }

    public Task RefreshAsync()
    {
        if (Phase != ScanPhase.Scanning && Phase != ScanPhase.Cleaning) ScanCommand.Execute(null);
        return Task.CompletedTask;
    }

    internal void WarnKeepOne() => _toasts.Show("SpaceGuard always keeps at least one copy of every file.", NotificationKind.Warning);

    [RelayCommand]
    private void AddFolder()
    {
        var folder = _files.PickFolder("Choose a folder to search for duplicates");
        if (folder is not null && !CustomFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)) CustomFolders.Add(folder);
    }

    [RelayCommand]
    private void RemoveFolder(string? folder)
    {
        if (folder is not null) CustomFolders.Remove(folder);
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ScanAsync(CancellationToken ct)
    {
        var roots = Drives.Where(d => d.IsSelected).Select(d => d.RootPath).Concat(CustomFolders).ToList();
        if (roots.Count == 0)
        {
            _toasts.Show("Pick at least one drive or folder.", NotificationKind.Warning);
            return;
        }

        Phase = ScanPhase.Scanning;
        ProgressIndeterminate = true;
        ProgressPercent = 0;
        ProgressText = "Looking for files…";
        var progress = new Progress<DuplicateScanProgress>(p =>
        {
            FilesSeen = p.FilesSeen;
            ProgressPath = p.CurrentPath is null ? null : PathUtil.Compact(p.CurrentPath, 90);
            ProgressIndeterminate = p.Phase == DuplicateScanPhase.Enumerating;
            ProgressPercent = p.Percent;
            ProgressText = p.Phase switch
            {
                DuplicateScanPhase.Enumerating => $"Looking for files… {p.FilesSeen:N0} found",
                DuplicateScanPhase.QuickHashing => $"Comparing {p.Candidates:N0} same-size files…",
                DuplicateScanPhase.FullHashing => $"Verifying content of {p.Candidates:N0} likely duplicates…",
                _ => "Grouping results…",
            };
        });

        try
        {
            var options = new DuplicateScanOptions
            {
                Roots = roots,
                MinimumSize = (long)(Math.Max(0.001, MinSizeMb) * ByteSize.MB),
                Kinds = KindFilter is { } k ? new[] { k } : Array.Empty<FileKind>(),
                IncludeHidden = IncludeHidden,
            };
            var groups = await _finder.FindAsync(options, progress, ct);
            _all = groups.Select(g => new DuplicateGroupViewModel(g, this)).ToList();
            foreach (var g in _all.Skip(30)) g.IsExpanded = false;
            ApplyStrategy("oldest");
            ApplyFilter();
            Phase = ScanPhase.Results;
        }
        catch (OperationCanceledException)
        {
            Phase = _all.Count > 0 ? ScanPhase.Results : ScanPhase.Setup;
            _toasts.Show("Duplicate search cancelled.");
        }
        catch (Exception ex)
        {
            _log.Error("Duplicate scan failed.", ex);
            Phase = ScanPhase.Setup;
            await _dialogs.ShowMessageAsync("Duplicate search failed", "Nothing was changed.", MessageKind.Error, ex.Message);
        }
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnResultKindFilterChanged(FileKind? value) => ApplyFilter();

    private void ApplyFilter()
    {
        VisibleGroups.Clear();
        foreach (var g in _all)
        {
            if (ResultKindFilter is { } k && g.Kind != k) continue;
            if (!string.IsNullOrWhiteSpace(SearchText) && !g.Matches(SearchText)) continue;
            VisibleGroups.Add(g);
        }
        GroupCount = _all.Count;
        TotalWasted = _all.Sum(g => g.WastedBytes);
        RecalculateSelection();
        OnPropertyChanged(nameof(HasNoResults));
    }

    internal void RecalculateSelection()
    {
        SelectedBytes = _all.Sum(g => g.SelectedBytes);
        SelectedCount = _all.Sum(g => g.SelectedCount);
    }

    [RelayCommand]
    private void ApplyStrategy(string strategy)
    {
        foreach (var g in _all) g.ApplyStrategy(strategy);
        RecalculateSelection();
    }

    [RelayCommand]
    private void OpenLocation(DuplicateFileViewModel? file)
    {
        if (file is not null) _system.OpenInExplorer(file.Path);
    }

    private bool CanAct() => SelectedCount > 0 && Phase == ScanPhase.Results;

    [RelayCommand(CanExecute = nameof(CanAct))]
    private Task DeleteSelectedAsync() =>
        RemoveSelectedAsync(_settings.Current.UseRecycleBinForUserFiles ? DeleteMode.RecycleBin : DeleteMode.Permanent);

    [RelayCommand(CanExecute = nameof(CanAct))]
    private Task MoveSelectedAsync() => RemoveSelectedAsync(DeleteMode.MoveToFolder);

    private async Task RemoveSelectedAsync(DeleteMode mode)
    {
        var selected = _all.SelectMany(g => g.Files.Where(f => f.IsSelected).Select(f => (Group: g, File: f))).ToList();
        if (selected.Count == 0) return;

        // Final safety net: never remove every copy.
        if (_all.Any(g => g.Files.All(f => f.IsSelected)))
        {
            _toasts.Show("A group has every copy selected. Keep at least one copy.", NotificationKind.Error);
            return;
        }

        var s = _settings.Current;
        var total = selected.Sum(x => x.Group.FileSize);
        var lines = selected.GroupBy(x => x.Group.Kind)
            .Select(g => new ConfirmationLine(g.Key == FileKind.Other ? "Other files" : g.Key + " files", g.Count(), g.Sum(x => x.Group.FileSize), RiskLevel.Review, "Copy"))
            .OrderByDescending(l => l.Bytes).ToList();

        var request = new ConfirmationRequest
        {
            Title = mode == DeleteMode.MoveToFolder ? "Move duplicates to review folder?" : "Remove duplicate copies?",
            Message = $"{Format.Plural(selected.Count, "duplicate copy", "duplicate copies")} will be removed. One copy of every file is always kept.",
            Lines = lines,
            TotalBytes = total,
            TotalItems = selected.Count,
            ConfirmText = s.DryRunMode ? "Run simulation" : mode == DeleteMode.MoveToFolder ? "Move files" : $"Remove {ByteSize.Format(total)}",
            IsDryRun = s.DryRunMode,
            ModeDescription = _guard.DescribeMode(mode, s.DryRunMode),
            RequireAcknowledgement = mode == DeleteMode.Permanent && !s.DryRunMode,
            AcknowledgementText = "I understand these files will be permanently deleted (not sent to the Recycle Bin).",
        };
        if (!await _dialogs.ConfirmAsync(request)) return;
        if (!await _guard.AuthorizeAsync()) return;

        Phase = ScanPhase.Cleaning;
        ProgressIndeterminate = false;
        ProgressText = "Removing duplicates…";
        var progress = new Progress<CleanProgress>(p =>
        {
            ProgressPercent = p.Percent;
            ProgressPath = p.CurrentPath is null ? null : PathUtil.Compact(p.CurrentPath, 90);
        });

        try
        {
            var items = selected.Select(x => new ScanItem { Path = x.File.Path, CategoryId = "duplicates", Size = x.Group.FileSize, LastModifiedUtc = x.File.Model.LastModifiedUtc }).ToList();
            var result = await _cleaning.CleanAsync(items, new CleanOptions { Mode = mode, DryRun = s.DryRunMode, MoveDestination = s.DuplicateReviewFolder }, progress, CancellationToken.None);

            if (!result.DryRun)
            {
                var removedPaths = result.Outcomes.Where(o => o.Status == ItemStatus.Removed).Select(o => o.Item.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var x in selected.Where(x => removedPaths.Contains(x.File.Path))) x.File.IsRemoving = true;
                if (s.Animations != AnimationLevel.Off) await Task.Delay(400);
                foreach (var g in _all.ToList())
                {
                    foreach (var f in g.Files.Where(f => removedPaths.Contains(f.Path)).ToList()) g.Files.Remove(f);
                    if (g.Files.Count < 2) _all.Remove(g);
                }
            }

            _history.Add(new HistoryEntry
            {
                FreedBytes = mode == DeleteMode.MoveToFolder ? 0 : result.FreedBytes,
                ItemsRemoved = result.RemovedCount,
                ItemsFailed = result.FailedCount,
                Kind = mode == DeleteMode.MoveToFolder ? "Duplicates moved" : "Duplicates removed",
                DryRun = result.DryRun,
                DurationSeconds = result.Duration.TotalSeconds,
            });

            ApplyFilter();
            Phase = ScanPhase.Results;
            _toasts.Show(result.DryRun
                ? $"Simulation: {ByteSize.Format(result.FreedBytes)} would be freed."
                : $"{Format.Plural(result.RemovedCount, "copy", "copies")} removed · {ByteSize.Format(result.FreedBytes)}" +
                  (result.FailedCount > 0 ? $" · {result.FailedCount} skipped" : string.Empty), NotificationKind.Success);
        }
        catch (Exception ex)
        {
            _log.Error("Removing duplicates failed.", ex);
            Phase = ScanPhase.Results;
            await _dialogs.ShowMessageAsync("Couldn't remove duplicates", ex.Message, MessageKind.Error);
        }
    }

    [RelayCommand]
    private void NewSearch() => Phase = ScanPhase.Setup;

    [RelayCommand]
    private void Export()
    {
        var path = _files.SaveFile("Export duplicates", "CSV spreadsheet (*.csv)|*.csv", "SpaceGuard duplicates.csv");
        if (path is null) return;
        _reports.ExportFileList(_all.SelectMany(g => g.Files.Select(f => (f.Path, g.FileSize, f.Model.LastModifiedUtc))), "Duplicate files", path);
        _toasts.Show("Duplicate list exported.", NotificationKind.Success);
    }
}
