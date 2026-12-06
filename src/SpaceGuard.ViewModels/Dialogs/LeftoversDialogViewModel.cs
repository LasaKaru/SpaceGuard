using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Apps;

namespace SpaceGuard.ViewModels.Dialogs;

public sealed partial class LeftoverEntryViewModel : ObservableObject
{
    private readonly LeftoversDialogViewModel _owner;

    public LeftoverEntryViewModel(LeftoversDialogViewModel owner, string title, string detail, long bytes, bool isRegistry, object model)
    {
        _owner = owner;
        Title = title;
        Detail = detail;
        Bytes = bytes;
        IsRegistry = isRegistry;
        Model = model;
    }

    public string Title { get; }
    public string Detail { get; }
    public long Bytes { get; }
    public bool IsRegistry { get; }
    public string Icon => IsRegistry ? "Settings" : "Folder";
    public object Model { get; }

    [ObservableProperty] private bool _isSelected = true;

    partial void OnIsSelectedChanged(bool value) => _owner.Recalculate();
}

/// <summary>Shown after an uninstaller finishes: what the app left behind, each item can be unticked.</summary>
public sealed partial class LeftoversDialogViewModel : DialogViewModelBase
{
    public LeftoversDialogViewModel(LeftoverScan scan, bool isDryRun)
    {
        Scan = scan;
        IsDryRun = isDryRun;
        Entries = scan.Folders
            .Select(f => new LeftoverEntryViewModel(this, f.Path, $"{f.Reason} · {f.Files:N0} files", f.Bytes, false, f))
            .Concat(scan.RegistryKeys.Select(k => new LeftoverEntryViewModel(this, k.FullKey, "Settings key in the registry (backed up first)", 0, true, k)))
            .ToList();
        Recalculate();
    }

    public LeftoverScan Scan { get; }
    public string AppName => Scan.App.Name;
    public string Title => $"{Scan.App.Name} left some things behind";
    public bool IsDryRun { get; }
    public IReadOnlyList<LeftoverEntryViewModel> Entries { get; }
    public bool HasAdminKeys => Scan.RegistryKeys.Any(k => k.RequiresAdmin);

    public IReadOnlyList<LeftoverFolder> SelectedFolders =>
        Entries.Where(e => e.IsSelected && !e.IsRegistry).Select(e => (LeftoverFolder)e.Model).ToList();

    public IReadOnlyList<RegistryIssue> SelectedKeys =>
        Entries.Where(e => e.IsSelected && e.IsRegistry).Select(e => (RegistryIssue)e.Model).ToList();

    [ObservableProperty] private long _selectedBytes;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CleanCommand))]
    private int _selectedCount;

    internal void Recalculate()
    {
        SelectedBytes = Entries.Where(e => e.IsSelected).Sum(e => e.Bytes);
        SelectedCount = Entries.Count(e => e.IsSelected);
    }

    private bool CanClean() => SelectedCount > 0;

    [RelayCommand(CanExecute = nameof(CanClean))]
    private void Clean() => Complete(true);
}
