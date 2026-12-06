using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.RegistryCleaning;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.ViewModels.Abstractions;
using SpaceGuard.ViewModels.Dialogs;
using SpaceGuard.ViewModels.Infrastructure;

namespace SpaceGuard.ViewModels.Pages;

public sealed partial class RegistryIssueViewModel : ObservableObject
{
    private readonly RegistryGroupViewModel _group;

    public RegistryIssueViewModel(RegistryIssue model, RegistryGroupViewModel group)
    {
        Model = model;
        _group = group;
    }

    public RegistryIssue Model { get; }
    public string Title => Model.Title;
    public string? Detail => Model.Detail;
    public string Location => Model.IsWholeKey ? Model.FullKey : $"{Model.FullKey}  →  {(Model.ValueName!.Length == 0 ? "(Default)" : Model.ValueName)}";
    public bool RequiresAdmin => Model.RequiresAdmin;

    [ObservableProperty] private bool _isSelected = true;

    partial void OnIsSelectedChanged(bool value) => _group.OnItemSelectionChanged();
}

public sealed partial class RegistryGroupViewModel : ObservableObject
{
    private readonly RegistryViewModel _owner;
    private bool _updating;

    public RegistryGroupViewModel(RegistryIssueKind kind, RegistryViewModel owner)
    {
        Kind = kind;
        _owner = owner;
    }

    public RegistryIssueKind Kind { get; }
    public string Name => RegistryViewModel.DisplayName(Kind);
    public string Description => RegistryViewModel.Describe(Kind);
    public string Icon => RegistryViewModel.IconFor(Kind);
    public ObservableCollection<RegistryIssueViewModel> Items { get; } = new();
    public int Count => Items.Count;
    public int SelectedCount => Items.Count(i => i.IsSelected);

    [ObservableProperty] private bool _isExpanded;

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;

    /// <summary>Three-state: true (all), false (none), null (some).</summary>
    public bool? IsSelected
    {
        get
        {
            var selected = SelectedCount;
            return selected == 0 ? false : selected == Items.Count ? true : null;
        }
        set
        {
            var target = value != false;
            _updating = true;
            foreach (var item in Items) item.IsSelected = target;
            _updating = false;
            OnItemSelectionChanged();
        }
    }

    internal void Remove(RegistryIssueViewModel item)
    {
        Items.Remove(item);
        OnPropertyChanged(nameof(Count));
        OnItemSelectionChanged();
    }

    internal void OnItemSelectionChanged()
    {
        if (_updating) return;
        OnPropertyChanged(nameof(IsSelected));
        OnPropertyChanged(nameof(SelectedCount));
        _owner.UpdateTotals();
    }
}

/// <summary>Optimize → Registry: finds entries that point at files that are gone, backs up, then removes them.</summary>
public sealed partial class RegistryViewModel : ObservableObject
{
    private readonly IRegistryCleanerService _cleaner;
    private readonly ISettingsService _settings;
    private readonly ISystemActionService _system;
    private readonly IDialogService _dialogs;
    private readonly ICleaningGuard _guard;
    private readonly IToastService _toasts;
    private readonly IAppShell _shell;
    private readonly ILogService _log;

    public RegistryViewModel(IRegistryCleanerService cleaner, ISettingsService settings, ISystemActionService system, IDialogService dialogs,
        ICleaningGuard guard, IToastService toasts, IAppShell shell, ILogService log)
    {
        _cleaner = cleaner;
        _settings = settings;
        _system = system;
        _dialogs = dialogs;
        _guard = guard;
        _toasts = toasts;
        _shell = shell;
        _log = log;
    }

    public ObservableCollection<RegistryGroupViewModel> Groups { get; } = new();
    public ObservableCollection<RegistryBackup> Backups { get; } = new();

    public bool IsElevated => _shell.IsElevated;
    public int IgnoredCount => _settings.Current.RegistryIgnore.Count;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(ShowIntro))]
    private bool _isScanning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(ShowIntro))]
    private bool _hasScanned;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(HasIssues))]
    private int _issueCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFix))]
    private int _selectedCount;

    [ObservableProperty] private int _adminOnlyCount;
    [ObservableProperty] private bool _isFixing;
    [ObservableProperty] private string? _lastResult;

    public bool HasIssues => IssueCount > 0;
    public bool CanFix => SelectedCount > 0;
    public bool ShowEmpty => HasScanned && !IsScanning && IssueCount == 0;
    public bool ShowIntro => !HasScanned && !IsScanning;
    public bool HasBackups => Backups.Count > 0;

    /// <summary>Loads the backup list; scanning only happens when asked.</summary>
    public void Load() => LoadBackups();

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ScanAsync(CancellationToken ct)
    {
        IsScanning = true;
        LastResult = null;
        try
        {
            var issues = await _cleaner.ScanAsync(ct);
            Populate(issues);
            HasScanned = true;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _log.Error("Registry scan failed.", ex);
            _toasts.Show($"The registry scan failed: {ex.Message}", NotificationKind.Error);
        }
        finally
        {
            IsScanning = false;
        }
    }

    internal void Populate(IReadOnlyList<RegistryIssue> issues)
    {
        Groups.Clear();
        foreach (var g in issues.GroupBy(i => i.Kind).OrderBy(g => (int)g.Key))
        {
            var group = new RegistryGroupViewModel(g.Key, this);
            foreach (var issue in g.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase))
                group.Items.Add(new RegistryIssueViewModel(issue, group) { IsSelected = SelectByDefault(issue) });
            Groups.Add(group);
        }
        UpdateTotals();
    }

    /// <summary>Machine-wide entries can't be changed without admin rights, so they start unselected then.</summary>
    private bool SelectByDefault(RegistryIssue issue) => !issue.RequiresAdmin || IsElevated;

    internal void UpdateTotals()
    {
        var all = Groups.SelectMany(g => g.Items).ToList();
        IssueCount = all.Count;
        SelectedCount = all.Count(i => i.IsSelected);
        AdminOnlyCount = IsElevated ? 0 : all.Count(i => i.RequiresAdmin);
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var g in Groups) g.IsSelected = true;
    }

    [RelayCommand]
    private void SelectNone()
    {
        foreach (var g in Groups) g.IsSelected = false;
    }

    [RelayCommand]
    private async Task FixSelectedAsync()
    {
        var selected = Groups.SelectMany(g => g.Items).Where(i => i.IsSelected).ToList();
        if (selected.Count == 0) return;

        var warnings = new List<string>
        {
            "A .reg backup of every entry is saved first. You can restore it from this page at any time.",
        };
        var needAdmin = selected.Count(i => i.RequiresAdmin);
        if (needAdmin > 0 && !IsElevated)
            warnings.Add($"{needAdmin} machine-wide {(needAdmin == 1 ? "entry needs" : "entries need")} administrator rights and will be skipped unless you restart SpaceGuard as administrator.");

        var dryRun = _settings.Current.DryRunMode;
        var ok = await _dialogs.ConfirmAsync(new ConfirmationRequest
        {
            Title = "Fix registry issues?",
            Message = "Only entries that point at files or folders that no longer exist are removed. Each one is checked again right before it's removed.",
            Lines = Groups.Where(g => g.SelectedCount > 0)
                .Select(g => new ConfirmationLine(g.Name, g.SelectedCount, 0, RiskLevel.Review, g.Icon))
                .ToList(),
            TotalItems = selected.Count,
            Warnings = warnings,
            ConfirmText = dryRun ? "Simulate" : "Back up & fix",
            IsDryRun = dryRun,
            IsDestructive = true,
        });
        if (!ok || !await _guard.AuthorizeAsync()) return;

        IsFixing = true;
        try
        {
            var result = await _cleaner.FixAsync(selected.Select(i => i.Model).ToList());
            LastResult = Summarize(result);

            if (!result.DryRun && result.BackupPath is not null)
            {
                // Remove what is gone (or no longer broken); failed entries stay so the user can retry as admin.
                var failed = new HashSet<string>(result.FailedIds, StringComparer.OrdinalIgnoreCase);
                foreach (var item in selected.Where(i => !failed.Contains(i.Model.Id)))
                    Groups.FirstOrDefault(g => g.Items.Contains(item))?.Remove(item);
                foreach (var empty in Groups.Where(g => g.Count == 0).ToList()) Groups.Remove(empty);
                UpdateTotals();
            }
            LoadBackups();

            var kind = result.Failed > 0 ? NotificationKind.Warning : result.Fixed > 0 ? NotificationKind.Success : NotificationKind.Info;
            _toasts.Show(LastResult, kind);
        }
        catch (Exception ex)
        {
            _log.Error("Registry fix failed.", ex);
            _toasts.Show($"Registry cleanup failed: {ex.Message}", NotificationKind.Error);
        }
        finally
        {
            IsFixing = false;
        }
    }

    internal static string Summarize(RegistryFixResult r)
    {
        if (r.DryRun) return $"Dry run: {r.Fixed:N0} entries would be removed. A backup was still written so you can review it.";
        if (r.Fixed == 0 && r.Failed == 0)
            return r.BackupPath is null && r.Messages.Count > 0 ? r.Messages[0] : "Nothing needed fixing; the entries had already changed.";
        var parts = new List<string> { $"{r.Fixed:N0} {(r.Fixed == 1 ? "entry" : "entries")} removed" };
        if (r.Failed > 0) parts.Add($"{r.Failed:N0} couldn't be changed");
        if (r.Skipped > 0) parts.Add($"{r.Skipped:N0} skipped (already fixed or changed)");
        return string.Join(", ", parts) + ". Backup saved.";
    }

    [RelayCommand]
    private void Ignore(RegistryIssueViewModel? item)
    {
        if (item is null) return;
        _cleaner.Ignore(item.Model);
        Groups.FirstOrDefault(g => g.Items.Contains(item))?.Remove(item);
        foreach (var empty in Groups.Where(g => g.Count == 0).ToList()) Groups.Remove(empty);
        UpdateTotals();
        OnPropertyChanged(nameof(IgnoredCount));
        _toasts.Show($"\"{item.Title}\" will be ignored in future scans.", NotificationKind.Info);
    }

    [RelayCommand]
    private void ClearIgnored()
    {
        _settings.Update(s => s.RegistryIgnore.Clear());
        OnPropertyChanged(nameof(IgnoredCount));
        _toasts.Show("Ignored registry entries will show up again on the next scan.", NotificationKind.Info);
    }

    private void LoadBackups()
    {
        Backups.Clear();
        try
        {
            foreach (var b in _cleaner.GetBackups()) Backups.Add(b);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Couldn't list registry backups: {ex.Message}");
        }
        OnPropertyChanged(nameof(HasBackups));
    }

    [RelayCommand]
    private async Task RestoreAsync(RegistryBackup? backup)
    {
        if (backup is null) return;
        if (!await _dialogs.AskAsync("Restore registry backup?",
                $"This puts back the {backup.Entries:N0} entries saved on {backup.Created:d MMM yyyy 'at' HH:mm}. Machine-wide entries need administrator rights.",
                "Restore"))
            return;

        var (success, error) = await _cleaner.RestoreAsync(backup);
        if (success) _toasts.Show("Registry backup restored.", NotificationKind.Success);
        else await _dialogs.ShowMessageAsync("Couldn't restore the backup", error ?? "Unknown error.", MessageKind.Error);
    }

    [RelayCommand]
    private async Task DeleteBackupAsync(RegistryBackup? backup)
    {
        if (backup is null) return;
        if (!await _dialogs.AskAsync("Delete this backup?", "You won't be able to undo the registry changes it covers.", "Delete", destructive: true))
            return;
        try
        {
            _cleaner.DeleteBackup(backup);
            Backups.Remove(backup);
            OnPropertyChanged(nameof(HasBackups));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _toasts.Show($"Couldn't delete the backup: {ex.Message}", NotificationKind.Error);
        }
    }

    [RelayCommand]
    private void OpenBackupFolder()
    {
        Directory.CreateDirectory(_cleaner.BackupFolder);
        _system.OpenInExplorer(_cleaner.BackupFolder);
    }

    [RelayCommand]
    private void RestartAsAdmin() => _shell.RestartElevated();

    internal static string DisplayName(RegistryIssueKind kind) => kind switch
    {
        RegistryIssueKind.MissingSharedDll => "Missing shared DLLs",
        RegistryIssueKind.ObsoleteSoftware => "Obsolete software entries",
        RegistryIssueKind.InvalidAppPath => "Invalid application paths",
        RegistryIssueKind.BrokenStartupEntry => "Broken startup entries",
        RegistryIssueKind.MuiCache => "Stale program name cache",
        RegistryIssueKind.MissingInstallerFolder => "Missing installer folders",
        RegistryIssueKind.MissingHelpFile => "Missing help files",
        RegistryIssueKind.AppLeftover => "App leftovers",
        _ => kind.ToString(),
    };

    internal static string Describe(RegistryIssueKind kind) => kind switch
    {
        RegistryIssueKind.MissingSharedDll => "Reference counts for shared DLL files that were deleted.",
        RegistryIssueKind.ObsoleteSoftware => "Programs listed in Installed Apps whose uninstaller and folder are gone.",
        RegistryIssueKind.InvalidAppPath => "\"Run\" shortcuts (App Paths) pointing at programs that no longer exist.",
        RegistryIssueKind.BrokenStartupEntry => "Startup commands for programs that were removed.",
        RegistryIssueKind.MuiCache => "Cached display names for programs that are gone.",
        RegistryIssueKind.MissingInstallerFolder => "Installer records for folders that were deleted.",
        RegistryIssueKind.MissingHelpFile => "Help file registrations for files that were deleted.",
        RegistryIssueKind.AppLeftover => "Settings keys left behind by uninstalled apps.",
        _ => string.Empty,
    };

    internal static string IconFor(RegistryIssueKind kind) => kind switch
    {
        RegistryIssueKind.MissingSharedDll => "Package",
        RegistryIssueKind.ObsoleteSoftware => "App",
        RegistryIssueKind.InvalidAppPath => "Folder",
        RegistryIssueKind.BrokenStartupEntry => "Power",
        RegistryIssueKind.MuiCache => "History",
        RegistryIssueKind.MissingInstallerFolder => "Package",
        RegistryIssueKind.MissingHelpFile => "Document",
        RegistryIssueKind.AppLeftover => "Delete",
        _ => "File",
    };
}
