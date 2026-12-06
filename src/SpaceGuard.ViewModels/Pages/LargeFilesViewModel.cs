using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Services.Drives;
using SpaceGuard.Core.Services.LargeFiles;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Reports;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Utilities;
using SpaceGuard.ViewModels.Abstractions;
using SpaceGuard.ViewModels.Dialogs;
using SpaceGuard.ViewModels.Infrastructure;
using SpaceGuard.ViewModels.Items;

namespace SpaceGuard.ViewModels.Pages;

public sealed partial class LargeFileViewModel : ObservableObject
{
    private readonly LargeFilesViewModel _owner;

    public LargeFileViewModel(LargeFileItem model, double ratio, LargeFilesViewModel owner)
    {
        Model = model;
        Ratio = ratio;
        _owner = owner;
        _isProtected = model.IsProtected;
    }

    public LargeFileItem Model { get; }
    public string Path => Model.Path;
    public string Name => Model.Name;
    public string Folder => Model.Folder;
    public long Size => Model.Size;
    public double Ratio { get; }
    public FileKind Kind => Model.Kind;
    public string KindText => Kind == FileKind.Other ? (PathUtil.GetExtension(Path).TrimStart('.').ToUpperInvariant() is { Length: > 0 } e ? e : "File") : Kind.ToString();
    public DateTime Modified => Model.LastModifiedUtc.ToLocalTime();

    [ObservableProperty]
    private bool _isProtected;

    private bool _isSelected;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (value && IsProtected) value = false;
            if (SetProperty(ref _isSelected, value)) _owner.RecalculateSelection();
        }
    }

    [ObservableProperty] private bool _isRemoving;
}

public sealed partial class LargeFilesViewModel : ObservableObject, IPageViewModel, IRefreshable
{
    private readonly ILargeFileService _service;
    private readonly ICleaningService _cleaning;
    private readonly IDriveService _drives;
    private readonly ISettingsService _settings;
    private readonly IHistoryService _history;
    private readonly IDialogService _dialogs;
    private readonly ICleaningGuard _guard;
    private readonly IFilePickerService _files;
    private readonly ISystemActionService _system;
    private readonly IClipboardService _clipboard;
    private readonly IReportService _reports;
    private readonly IToastService _toasts;
    private readonly IMessenger _messenger;
    private readonly ILogService _log;
    private List<LargeFileViewModel> _all = new();
    private bool _initialized;

    public LargeFilesViewModel(ILargeFileService service, ICleaningService cleaning, IDriveService drives, ISettingsService settings,
        IHistoryService history, IDialogService dialogs, ICleaningGuard guard, IFilePickerService files, ISystemActionService system,
        IClipboardService clipboard, IReportService reports, IToastService toasts, IMessenger messenger, ILogService log)
    {
        _service = service;
        _cleaning = cleaning;
        _drives = drives;
        _settings = settings;
        _history = history;
        _dialogs = dialogs;
        _guard = guard;
        _files = files;
        _system = system;
        _clipboard = clipboard;
        _reports = reports;
        _toasts = toasts;
        _messenger = messenger;
        _log = log;
    }

    public ObservableCollection<DriveViewModel> Drives { get; } = new();
    public ObservableCollection<LargeFileViewModel> Results { get; } = new();

    public IReadOnlyList<EnumOption<long>> SizeOptions { get; } = new List<EnumOption<long>>
    {
        new(50 * ByteSize.MB, "Larger than 50 MB"),
        new(100 * ByteSize.MB, "Larger than 100 MB"),
        new(250 * ByteSize.MB, "Larger than 250 MB"),
        new(500 * ByteSize.MB, "Larger than 500 MB"),
        new(1 * ByteSize.GB, "Larger than 1 GB"),
        new(4 * ByteSize.GB, "Larger than 4 GB"),
    };

    public IReadOnlyList<EnumOption<int>> AgeOptions { get; } = new List<EnumOption<int>>
    {
        new(0, "Any date"),
        new(30, "Not modified in 30 days"),
        new(90, "Not modified in 3 months"),
        new(365, "Not modified in a year"),
        new(730, "Not modified in 2 years"),
    };

    public IReadOnlyList<EnumOption<FileKind?>> KindOptions { get; } = new List<EnumOption<FileKind?>>
    {
        new(null, "All file types"),
        new(FileKind.Video, "Videos"),
        new(FileKind.DiskImage, "Disk images & VMs"),
        new(FileKind.Archive, "Archives"),
        new(FileKind.Executable, "Installers & programs"),
        new(FileKind.Image, "Images"),
        new(FileKind.Audio, "Music & audio"),
        new(FileKind.Document, "Documents"),
        new(FileKind.Other, "Other"),
    };

    [ObservableProperty] private long _minimumSize = 100 * ByteSize.MB;
    [ObservableProperty] private int _ageDays;
    [ObservableProperty] private FileKind? _kindFilter;
    [ObservableProperty] private string? _customFolder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResults), nameof(IsEmpty))]
    private bool _isScanning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResults), nameof(IsEmpty))]
    private bool _hasScanned;

    [ObservableProperty] private long _filesSeen;
    [ObservableProperty] private string? _progressPath;
    [ObservableProperty] private string _searchText = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand))]
    private int _selectedCount;

    [ObservableProperty] private long _selectedBytes;
    [ObservableProperty] private long _totalBytes;

    public bool HasResults => HasScanned && !IsScanning && _all.Count > 0;
    public bool IsEmpty => HasScanned && !IsScanning && _all.Count == 0;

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
        if (!IsScanning) ScanCommand.Execute(null);
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void PickFolder()
    {
        var folder = _files.PickFolder("Search a specific folder");
        if (folder is not null) CustomFolder = folder;
    }

    [RelayCommand]
    private void ClearFolder() => CustomFolder = null;

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ScanAsync(CancellationToken ct)
    {
        var roots = string.IsNullOrEmpty(CustomFolder)
            ? Drives.Where(d => d.IsSelected).Select(d => d.RootPath).ToList()
            : new List<string> { CustomFolder };
        if (roots.Count == 0)
        {
            _toasts.Show("Pick at least one drive.", NotificationKind.Warning);
            return;
        }

        IsScanning = true;
        FilesSeen = 0;
        var progress = new Progress<FileSearchProgress>(p =>
        {
            FilesSeen = p.FilesSeen;
            ProgressPath = p.CurrentPath is null ? null : PathUtil.Compact(p.CurrentPath, 90);
        });

        try
        {
            var items = await _service.FindAsync(new LargeFileOptions
            {
                Roots = roots,
                MinimumSize = MinimumSize,
                Kinds = KindFilter is { } k ? new[] { k } : Array.Empty<FileKind>(),
                NotModifiedSinceUtc = AgeDays > 0 ? DateTime.UtcNow.AddDays(-AgeDays) : null,
                MaxResults = 500,
            }, progress, ct);

            var max = Math.Max(1, items.Count > 0 ? items[0].Size : 1);
            _all = items.Select(i => new LargeFileViewModel(i, i.Size / (double)max, this)).ToList();
            HasScanned = true;
            ApplyFilter();
        }
        catch (OperationCanceledException)
        {
            _toasts.Show("Search cancelled.");
        }
        catch (Exception ex)
        {
            _log.Error("Large file search failed.", ex);
            await _dialogs.ShowMessageAsync("Search failed", "Nothing was changed.", MessageKind.Error, ex.Message);
        }
        finally
        {
            IsScanning = false;
        }
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        Results.Clear();
        foreach (var f in _all)
            if (string.IsNullOrWhiteSpace(SearchText) || f.Path.Contains(SearchText, StringComparison.OrdinalIgnoreCase))
                Results.Add(f);
        TotalBytes = _all.Sum(f => f.Size);
        RecalculateSelection();
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(IsEmpty));
    }

    internal void RecalculateSelection()
    {
        SelectedCount = _all.Count(f => f.IsSelected);
        SelectedBytes = _all.Where(f => f.IsSelected).Sum(f => f.Size);
    }

    [RelayCommand]
    private void OpenLocation(LargeFileViewModel? file)
    {
        if (file is not null) _system.OpenInExplorer(file.Path);
    }

    [RelayCommand]
    private void CopyPath(LargeFileViewModel? file)
    {
        if (file is null) return;
        _clipboard.SetText(file.Path);
        _toasts.Show("Path copied.");
    }

    [RelayCommand]
    private void Protect(LargeFileViewModel? file)
    {
        if (file is null) return;
        _settings.Update(s =>
        {
            if (!s.NeverClean.Contains(file.Path, StringComparer.OrdinalIgnoreCase)) s.NeverClean.Add(file.Path);
        });
        file.IsSelected = false;
        file.IsProtected = true;
        _messenger.Send(new ProtectionChangedMessage());
        _toasts.Show($"\"{file.Name}\" is now protected.", NotificationKind.Success);
    }

    private bool CanDelete() => SelectedCount > 0;

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteSelectedAsync()
    {
        var selected = _all.Where(f => f.IsSelected && !f.IsProtected).ToList();
        if (selected.Count == 0) return;

        var s = _settings.Current;
        var mode = s.UseRecycleBinForUserFiles ? DeleteMode.RecycleBin : DeleteMode.Permanent;
        var total = selected.Sum(f => f.Size);
        var request = new ConfirmationRequest
        {
            Title = "Delete selected files?",
            Message = $"These are your own files. Double-check that you don't need {(selected.Count == 1 ? "it" : "them")}.",
            Lines = selected.Select(f => new ConfirmationLine(f.Name, 1, f.Size, RiskLevel.Review, "File")).Take(12).ToList(),
            TotalBytes = total,
            TotalItems = selected.Count,
            Warnings = selected.Count > 12 ? new[] { $"…and {selected.Count - 12} more files." } : Array.Empty<string>(),
            ConfirmText = s.DryRunMode ? "Run simulation" : $"Delete {ByteSize.Format(total)}",
            IsDryRun = s.DryRunMode,
            ModeDescription = _guard.DescribeMode(mode, s.DryRunMode),
            RequireAcknowledgement = mode == DeleteMode.Permanent && !s.DryRunMode,
            AcknowledgementText = "I understand these files will be permanently deleted.",
        };
        if (!await _dialogs.ConfirmAsync(request)) return;
        if (!await _guard.AuthorizeAsync()) return;

        var items = selected.Select(f => new ScanItem { Path = f.Path, CategoryId = "large-files", Size = f.Size, LastModifiedUtc = f.Model.LastModifiedUtc }).ToList();
        var result = await _cleaning.CleanAsync(items, new CleanOptions { Mode = mode, DryRun = s.DryRunMode }, null, CancellationToken.None);

        if (!result.DryRun)
        {
            var removed = result.Outcomes.Where(o => o.Status == ItemStatus.Removed).Select(o => o.Item.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var f in selected.Where(f => removed.Contains(f.Path))) f.IsRemoving = true;
            if (s.Animations != AnimationLevel.Off) await Task.Delay(400);
            _all.RemoveAll(f => removed.Contains(f.Path));
            ApplyFilter();
        }

        _history.Add(new HistoryEntry
        {
            FreedBytes = result.FreedBytes,
            ItemsRemoved = result.RemovedCount,
            ItemsFailed = result.FailedCount,
            Kind = "Large files",
            DryRun = result.DryRun,
            DurationSeconds = result.Duration.TotalSeconds,
        });
        _toasts.Show(result.DryRun
            ? $"Simulation: {ByteSize.Format(result.FreedBytes)} would be freed."
            : $"{ByteSize.Format(result.FreedBytes)} freed" + (result.FailedCount > 0 ? $" · {result.FailedCount} file(s) couldn't be removed" : string.Empty),
            result.FailedCount > 0 ? NotificationKind.Warning : NotificationKind.Success);
    }

    [RelayCommand]
    private void Export()
    {
        var path = _files.SaveFile("Export large files", "CSV spreadsheet (*.csv)|*.csv", "SpaceGuard large files.csv");
        if (path is null) return;
        _reports.ExportFileList(_all.Select(f => (f.Path, f.Size, f.Model.LastModifiedUtc)), "Large files", path);
        _toasts.Show("List exported.", NotificationKind.Success);
    }
}
