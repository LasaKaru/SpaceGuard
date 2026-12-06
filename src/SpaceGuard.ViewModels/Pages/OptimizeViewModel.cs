using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Optimization;
using SpaceGuard.Core.Services.Startup;
using SpaceGuard.ViewModels.Abstractions;
using SpaceGuard.ViewModels.Dialogs;
using SpaceGuard.ViewModels.Infrastructure;

namespace SpaceGuard.ViewModels.Pages;

public sealed partial class StartupItemViewModel : ObservableObject
{
    private readonly OptimizeViewModel _owner;
    private bool _isEnabled;

    public StartupItemViewModel(StartupItem model, OptimizeViewModel owner)
    {
        Model = model;
        _owner = owner;
        _isEnabled = model.IsEnabled;
    }

    public StartupItem Model { get; private set; }
    public string Name => Model.Name;
    public string Publisher => Model.Publisher ?? "Unknown publisher";
    public string Command => Model.Command;
    public string SourceText => Model.SourceText;
    public StartupImpact Impact => Model.Impact;
    public string ImpactText => Model.Impact switch
    {
        StartupImpact.High => "High impact",
        StartupImpact.Medium => "Medium impact",
        StartupImpact.Low => "Low impact",
        _ => "Not measured",
    };
    public bool RequiresAdmin => Model.RequiresAdmin;

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled == value) return;
            if (_owner.TrySetStartup(this, value))
            {
                _isEnabled = value;
                Model = Model with { IsEnabled = value };
            }
            OnPropertyChanged();
        }
    }
}

public sealed partial class RecommendationViewModel : ObservableObject
{
    private readonly OptimizeViewModel _owner;

    public RecommendationViewModel(Recommendation model, OptimizeViewModel owner)
    {
        _model = model;
        _owner = owner;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsApplied), nameof(StateText), nameof(CurrentValue))]
    private Recommendation _model;

    [ObservableProperty] private bool _isBusy;

    public string Title => Model.Title;
    public string Description => Model.Description;
    public bool IsRecommended => Model.IsRecommended;
    public RiskLevel Risk => Model.Risk;
    public bool RequiresAdmin => Model.RequiresAdmin;
    public bool IsApplied => Model.State == RecommendationState.Applied;
    public string? CurrentValue => Model.CurrentValue;
    public string StateText => IsApplied ? "Applied" : $"Currently: {Model.CurrentValue}";
    public string KindText => Model.Kind == RecommendationKind.Service ? "Service" : "Setting";

    [RelayCommand]
    private Task Apply() => _owner.ApplyAsync(this);

    [RelayCommand]
    private Task Revert() => _owner.RevertAsync(this);
}

public sealed partial class OptimizeViewModel : ObservableObject, IPageViewModel, IRefreshable
{
    private readonly IStartupService _startup;
    private readonly IOptimizationService _optimization;
    private readonly IDiskHealthService _health;
    private readonly ISystemActionService _system;
    private readonly IDialogService _dialogs;
    private readonly IToastService _toasts;
    private readonly IAppShell _shell;
    private readonly ILogService _log;
    private bool _loaded;

    public OptimizeViewModel(IStartupService startup, IOptimizationService optimization, IDiskHealthService health, ISystemActionService system,
        IDialogService dialogs, IToastService toasts, IAppShell shell, ILogService log, RegistryViewModel registry)
    {
        Registry = registry;
        _startup = startup;
        _optimization = optimization;
        _health = health;
        _system = system;
        _dialogs = dialogs;
        _toasts = toasts;
        _shell = shell;
        _log = log;
    }

    /// <summary>The Registry tab.</summary>
    public RegistryViewModel Registry { get; }

    public ObservableCollection<StartupItemViewModel> StartupItems { get; } = new();
    public ObservableCollection<RecommendationViewModel> Recommendations { get; } = new();
    public ObservableCollection<DiskHealthInfo> Disks { get; } = new();

    public bool IsElevated => _shell.IsElevated;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private int _enabledStartupCount;
    [ObservableProperty] private int _highImpactCount;
    [ObservableProperty] private int _pendingRecommendations;

    public async Task OnNavigatedToAsync()
    {
        if (_loaded) return;
        _loaded = true;
        await LoadAsync();
    }

    public Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private async Task LoadAsync()
    {
        IsLoading = true;
        Registry.Load();
        try
        {
            var startupTask = _startup.GetItemsAsync();
            var recTask = _optimization.GetRecommendationsAsync();
            var diskTask = _health.GetDisksAsync();
            await Task.WhenAll(startupTask, recTask, diskTask);

            StartupItems.Clear();
            foreach (var item in startupTask.Result) StartupItems.Add(new StartupItemViewModel(item, this));
            Recommendations.Clear();
            foreach (var rec in recTask.Result) Recommendations.Add(new RecommendationViewModel(rec, this));
            Disks.Clear();
            foreach (var d in diskTask.Result) Disks.Add(d);
            UpdateCounts();
        }
        catch (Exception ex)
        {
            _log.Error("Loading optimization data failed.", ex);
            _toasts.Show("Some optimization information couldn't be loaded.", NotificationKind.Warning);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void UpdateCounts()
    {
        EnabledStartupCount = StartupItems.Count(s => s.IsEnabled);
        HighImpactCount = StartupItems.Count(s => s.IsEnabled && s.Impact == StartupImpact.High);
        PendingRecommendations = Recommendations.Count(r => r.IsRecommended && !r.IsApplied);
    }

    internal bool TrySetStartup(StartupItemViewModel item, bool enabled)
    {
        if (item.RequiresAdmin && !IsElevated)
        {
            _toasts.Show($"\"{item.Name}\" starts for all users. Restart SpaceGuard as administrator to change it.", NotificationKind.Warning);
            return false;
        }
        try
        {
            _startup.SetEnabled(item.Model, enabled);
            _toasts.Show($"\"{item.Name}\" {(enabled ? "will start" : "won't start")} with Windows.", NotificationKind.Success);
            EnabledStartupCount = StartupItems.Count(s => ReferenceEquals(s, item) ? enabled : s.IsEnabled);
            HighImpactCount = StartupItems.Count(s => (ReferenceEquals(s, item) ? enabled : s.IsEnabled) && s.Impact == StartupImpact.High);
            return true;
        }
        catch (Exception ex)
        {
            _log.Warn($"Startup toggle failed: {ex.Message}");
            _toasts.Show($"Couldn't change \"{item.Name}\": {ex.Message}", NotificationKind.Error);
            return false;
        }
    }

    internal async Task ApplyAsync(RecommendationViewModel rec)
    {
        if (rec.RequiresAdmin && !IsElevated)
        {
            _toasts.Show("Restart SpaceGuard as administrator to change Windows services.", NotificationKind.Warning);
            return;
        }
        if (rec.Risk != RiskLevel.Safe &&
            !await _dialogs.AskAsync(rec.Title, $"{rec.Description}\n\nYou can undo this at any time from this page.", "Apply"))
            return;

        rec.IsBusy = true;
        var (ok, message) = await _optimization.ApplyAsync(rec.Model);
        rec.IsBusy = false;
        if (ok) rec.Model = rec.Model with { State = RecommendationState.Applied, CurrentValue = rec.Model.TargetValue };
        _toasts.Show(message, ok ? NotificationKind.Success : NotificationKind.Error);
        UpdateCounts();
    }

    internal async Task RevertAsync(RecommendationViewModel rec)
    {
        rec.IsBusy = true;
        var (ok, message) = await _optimization.RevertAsync(rec.Model);
        rec.IsBusy = false;
        if (ok) rec.Model = rec.Model with { State = RecommendationState.NotApplied };
        _toasts.Show(message, ok ? NotificationKind.Success : NotificationKind.Error);
        UpdateCounts();
    }

    [RelayCommand]
    private async Task SafeOptimizeAsync()
    {
        var pending = Recommendations.Where(r => r.IsRecommended && !r.IsApplied && (!r.RequiresAdmin || IsElevated)).ToList();
        if (pending.Count == 0)
        {
            _toasts.Show(Recommendations.Any(r => r.IsRecommended && !r.IsApplied)
                ? "The remaining recommendations need administrator rights."
                : "Everything recommended is already applied.", NotificationKind.Info);
            return;
        }

        var ok = await _dialogs.ConfirmAsync(new ConfirmationRequest
        {
            Title = "Apply safe optimizations?",
            Message = "Only well-understood, reversible changes are included. Each one can be undone from this page.",
            Lines = pending.Select(p => new ConfirmationLine(p.Title, 1, 0, RiskLevel.Safe, "Speed")).ToList(),
            TotalItems = pending.Count,
            ConfirmText = "Apply",
            IsDestructive = false,
        });
        if (!ok) return;

        var applied = 0;
        foreach (var rec in pending)
        {
            rec.IsBusy = true;
            var (success, _) = await _optimization.ApplyAsync(rec.Model);
            rec.IsBusy = false;
            if (!success) continue;
            applied++;
            rec.Model = rec.Model with { State = RecommendationState.Applied, CurrentValue = rec.Model.TargetValue };
        }
        UpdateCounts();
        _toasts.Show($"{applied} of {pending.Count} optimizations applied.", applied == pending.Count ? NotificationKind.Success : NotificationKind.Warning);
    }

    [RelayCommand]
    private void OpenStartupLocation(StartupItemViewModel? item)
    {
        if (item?.Model.ExecutablePath is { } exe) _system.OpenInExplorer(exe);
    }

    [RelayCommand]
    private void OpenStorageSettings() => _system.OpenUri("ms-settings:storagesense");

    [RelayCommand]
    private void OpenDiskCleanup() => _system.LaunchDiskCleanup();

    [RelayCommand]
    private void RestartAsAdmin() => _shell.RestartElevated();
}
