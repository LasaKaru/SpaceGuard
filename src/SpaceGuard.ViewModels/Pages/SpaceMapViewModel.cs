using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Analyzer;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Services.Drives;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Utilities;
using SpaceGuard.ViewModels.Abstractions;
using SpaceGuard.ViewModels.Items;

namespace SpaceGuard.ViewModels.Pages;

public sealed record BreadcrumbItem(string Name, string Path);

public enum SpaceMapView
{
    List,
    Treemap,
}

public sealed class FolderNodeViewModel
{
    public FolderNodeViewModel(FolderSizeNode model, long parentTotal, long largest)
    {
        Model = model;
        Percent = parentTotal > 0 ? model.Size * 100d / parentTotal : 0;
        Ratio = largest > 0 ? model.Size / (double)largest : 0;
    }

    public FolderSizeNode Model { get; }
    public string Name => Model.Name;
    public string Path => Model.Path;
    public long Size => Model.Size;
    public bool IsDirectory => Model.IsDirectory;
    public bool IsProtected => Model.IsProtected;
    public double Percent { get; }
    public double Ratio { get; }
    public string PercentText => Percent >= 0.1 ? $"{Percent:0.#}%" : "<0.1%";
    public string Detail => IsDirectory ? $"{Model.FileCount:N0} files" : FileTypeClassifier.Classify(Path).ToString();
    public FileKind Kind => IsDirectory ? FileKind.Other : FileTypeClassifier.Classify(Path);
}

/// <summary>"What's taking space?" – an interactive, read-only drill-down.</summary>
public sealed partial class SpaceMapViewModel : ObservableObject, IPageViewModel, IRefreshable
{
    private readonly ISpaceAnalyzerService _analyzer;
    private readonly IDriveService _drives;
    private readonly ISystemActionService _system;
    private readonly ILogService _log;
    private readonly Dictionary<string, IReadOnlyList<FolderSizeNode>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _cts;
    private bool _initialized;

    public SpaceMapViewModel(ISpaceAnalyzerService analyzer, IDriveService drives, ISystemActionService system, ILogService log)
    {
        _analyzer = analyzer;
        _drives = drives;
        _system = system;
        _log = log;
    }

    public ObservableCollection<DriveViewModel> Drives { get; } = new();
    public ObservableCollection<BreadcrumbItem> Breadcrumbs { get; } = new();
    public ObservableCollection<FolderNodeViewModel> Nodes { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLocation))]
    private string? _currentPath;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string? _loadingPath;
    [ObservableProperty] private long _totalSize;
    [ObservableProperty] private string? _error;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTreemap), nameof(IsList))]
    private SpaceMapView _view = SpaceMapView.Treemap;

    public bool IsTreemap => View == SpaceMapView.Treemap;
    public bool IsList => View == SpaceMapView.List;

    public bool HasLocation => CurrentPath is not null;

    public async Task OnNavigatedToAsync()
    {
        if (_initialized) return;
        _initialized = true;
        foreach (var d in _drives.GetDrives()) Drives.Add(new DriveViewModel(d));
        await Task.CompletedTask;
    }

    public Task RefreshAsync()
    {
        if (CurrentPath is null) return Task.CompletedTask;
        _cache.Remove(CurrentPath);
        return LoadAsync(CurrentPath);
    }

    [RelayCommand]
    private Task OpenDrive(DriveViewModel? drive) => drive is null ? Task.CompletedTask : LoadAsync(drive.RootPath);

    [RelayCommand]
    private Task OpenUserProfile() => LoadAsync(KnownPaths.UserProfile);

    [RelayCommand]
    private Task Open(FolderNodeViewModel? node)
    {
        if (node is null) return Task.CompletedTask;
        if (node.IsDirectory) return LoadAsync(node.Path);
        _system.OpenInExplorer(node.Path);
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task NavigateTo(BreadcrumbItem? crumb) => crumb is null ? Task.CompletedTask : LoadAsync(crumb.Path);

    [RelayCommand]
    private Task Up()
    {
        if (CurrentPath is null) return Task.CompletedTask;
        var parent = PathUtil.GetDirectory(CurrentPath);
        if (string.IsNullOrEmpty(parent) || parent.Equals(CurrentPath, StringComparison.OrdinalIgnoreCase))
        {
            CurrentPath = null;
            Nodes.Clear();
            Breadcrumbs.Clear();
            return Task.CompletedTask;
        }
        return LoadAsync(parent);
    }

    [RelayCommand]
    private void Home()
    {
        _cts?.Cancel();
        CurrentPath = null;
        Nodes.Clear();
        Breadcrumbs.Clear();
        IsLoading = false;
    }

    [RelayCommand]
    private void ShowInExplorer(FolderNodeViewModel? node) => _system.OpenInExplorer(node?.Path ?? CurrentPath ?? string.Empty);

    private async Task LoadAsync(string path)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        CurrentPath = path;
        BuildBreadcrumbs(path);
        Error = null;
        Nodes.Clear();

        try
        {
            if (!_cache.TryGetValue(path, out var nodes))
            {
                IsLoading = true;
                var progress = new Progress<string>(p => LoadingPath = PathUtil.Compact(p, 80));
                nodes = await _analyzer.GetChildrenAsync(path, progress, cts.Token);
                _cache[path] = nodes;
            }
            if (cts.IsCancellationRequested) return;

            TotalSize = nodes.Sum(n => n.Size);
            var largest = nodes.Count > 0 ? nodes[0].Size : 0;
            foreach (var n in nodes.Take(200)) Nodes.Add(new FolderNodeViewModel(n, TotalSize, largest));
            if (nodes.Count == 0) Error = "This folder is empty or can't be read.";
        }
        catch (OperationCanceledException)
        {
            // navigated elsewhere
        }
        catch (Exception ex)
        {
            _log.Warn($"Analyzer failed for {path}: {ex.Message}");
            Error = "This folder can't be read.";
        }
        finally
        {
            if (ReferenceEquals(_cts, cts)) IsLoading = false;
        }
    }

    private void BuildBreadcrumbs(string path)
    {
        Breadcrumbs.Clear();
        var root = PathUtil.GetRoot(path);
        Breadcrumbs.Add(new BreadcrumbItem(root.TrimEnd('\\'), root));
        var current = root;
        foreach (var segment in path[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            current = System.IO.Path.Combine(current, segment);
            Breadcrumbs.Add(new BreadcrumbItem(segment, current));
        }
    }
}
