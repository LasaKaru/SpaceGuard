using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Apps;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Utilities;
using SpaceGuard.ViewModels.Abstractions;
using SpaceGuard.ViewModels.Dialogs;
using SpaceGuard.ViewModels.Infrastructure;

namespace SpaceGuard.ViewModels.Pages;

public enum AppSort
{
    Size,
    Name,
    InstallDate,
    Publisher,
}

public sealed partial class InstalledAppViewModel : ObservableObject
{
    public InstalledAppViewModel(InstalledApp model)
    {
        Model = model;
        _size = model.ReportedBytes;
    }

    public InstalledApp Model { get; }
    public string Name => Model.Name;
    public string? Publisher => Model.Publisher;
    public string? Version => Model.Version;
    public DateTime? InstallDate => Model.InstallDate;
    public string? InstallLocation => Model.InstallLocation;
    public bool HasLocation => !string.IsNullOrEmpty(Model.InstallLocation);
    public bool CanUninstall => Model.CanUninstall;
    public string Initial => Name.Length > 0 ? char.ToUpperInvariant(Name[0]).ToString() : "?";
    public string ScopeText => Model.Scope == AppScope.User ? "Current user" : Model.Is32Bit ? "All users · 32-bit" : "All users";

    public string Details => string.Join("  ·  ", new[]
    {
        Publisher,
        string.IsNullOrEmpty(Version) ? null : $"v{Version}",
        InstallDate is { } d ? $"Installed {d:d MMM yyyy}" : null,
    }.Where(s => !string.IsNullOrEmpty(s)));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSize))]
    private long _size;

    [ObservableProperty] private bool _isMeasured;
    [ObservableProperty] private double _ratio;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    private bool _isUninstalling;

    /// <summary>"Waiting for the uninstaller…", "Looking for leftovers…".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    private string? _status;

    public bool HasStatus => IsUninstalling && !string.IsNullOrEmpty(Status);

    public bool HasSize => Size > 0;
}

public sealed partial class AppsViewModel : ObservableObject, IPageViewModel, IRefreshable
{
    private readonly IInstalledAppsService _apps;
    private readonly ISystemActionService _system;
    private readonly IDialogService _dialogs;
    private readonly IClipboardService _clipboard;
    private readonly IToastService _toasts;
    private readonly IMessenger _messenger;
    private readonly ILogService _log;
    private readonly IAppLeftoverService _leftovers;
    private readonly ICleaningGuard _guard;
    private readonly IHistoryService _history;
    private readonly ISettingsService _settings;
    private List<InstalledAppViewModel> _all = new();
    private CancellationTokenSource? _measureCts;
    private readonly CancellationTokenSource _lifetime = new();

    /// <summary>How long to wait for an uninstaller before giving up on the leftover check.</summary>
    internal static TimeSpan UninstallWaitTimeout { get; set; } = TimeSpan.FromMinutes(30);

    public AppsViewModel(IInstalledAppsService apps, ISystemActionService system, IDialogService dialogs, IClipboardService clipboard,
        IToastService toasts, IMessenger messenger, ILogService log, IAppLeftoverService leftovers, ICleaningGuard guard,
        IHistoryService history, ISettingsService settings)
    {
        _leftovers = leftovers;
        _guard = guard;
        _history = history;
        _settings = settings;
        _apps = apps;
        _system = system;
        _dialogs = dialogs;
        _clipboard = clipboard;
        _toasts = toasts;
        _messenger = messenger;
        _log = log;
    }

    public ObservableCollection<InstalledAppViewModel> Apps { get; } = new();

    public IReadOnlyList<EnumOption<AppSort>> SortOptions { get; } = new List<EnumOption<AppSort>>
    {
        new(AppSort.Size, "Largest first"),
        new(AppSort.Name, "Name"),
        new(AppSort.InstallDate, "Recently installed"),
        new(AppSort.Publisher, "Publisher"),
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasApps), nameof(IsEmpty))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasApps), nameof(IsEmpty))]
    private bool _hasLoaded;

    [ObservableProperty] private bool _isMeasuring;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private AppSort _sort = AppSort.Size;
    [ObservableProperty] private int _totalCount;
    [ObservableProperty] private int _visibleCount;
    [ObservableProperty] private long _totalBytes;
    [ObservableProperty] private int _unknownSizeCount;

    public bool HasApps => HasLoaded && !IsLoading && _all.Count > 0;
    public bool IsEmpty => HasLoaded && !IsLoading && _all.Count == 0;

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnSortChanged(AppSort value) => ApplyFilter();

    public async Task OnNavigatedToAsync()
    {
        if (!HasLoaded && !IsLoading) await LoadAsync();
    }

    public Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (IsLoading) return;
        _measureCts?.Cancel();
        IsLoading = true;
        try
        {
            var apps = await _apps.GetAppsAsync();
            _all = apps.Select(a => new InstalledAppViewModel(a)).ToList();
            UpdateTotals();
            ApplyFilter();
        }
        catch (Exception ex)
        {
            _log.Error("Couldn't read installed apps.", ex);
            _toasts.Show("Couldn't read the list of installed apps.", NotificationKind.Error);
        }
        finally
        {
            IsLoading = false;
            HasLoaded = true;
        }
    }

    /// <summary>Measures install folders of apps whose installer didn't report a size.</summary>
    [RelayCommand]
    private async Task MeasureSizesAsync()
    {
        if (IsMeasuring) return;
        _measureCts?.Cancel();
        var cts = _measureCts = new CancellationTokenSource();
        IsMeasuring = true;
        var measured = 0;
        try
        {
            foreach (var app in _all.Where(a => !a.HasSize && !a.IsMeasured && a.HasLocation).ToList())
            {
                cts.Token.ThrowIfCancellationRequested();
                var bytes = await _apps.MeasureAsync(app.Model, cts.Token);
                app.IsMeasured = true;
                if (bytes > 0)
                {
                    app.Size = bytes;
                    measured++;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            IsMeasuring = false;
            UpdateTotals();
            ApplyFilter();
        }
        _toasts.Show(measured == 0 ? "No more sizes could be measured." : $"Measured {measured} app folder(s).", NotificationKind.Info);
    }

    [RelayCommand]
    private void StopMeasuring() => _measureCts?.Cancel();

    [RelayCommand]
    private void OpenLocation(InstalledAppViewModel? app)
    {
        if (app?.InstallLocation is { } path) _system.OpenInExplorer(path);
    }

    [RelayCommand]
    private void CopyName(InstalledAppViewModel? app)
    {
        if (app is null) return;
        _clipboard.SetText(string.IsNullOrEmpty(app.Version) ? app.Name : $"{app.Name} {app.Version}");
        _toasts.Show("Copied to clipboard.", NotificationKind.Info);
    }

    [RelayCommand]
    private void OpenWindowsSettings() => _system.OpenUri("ms-settings:appsfeatures");

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task UninstallAsync(InstalledAppViewModel? app)
    {
        if (app is null || app.IsUninstalling) return;
        if (!app.CanUninstall)
        {
            await _dialogs.ShowMessageAsync("Can't uninstall here", $"{app.Name} doesn't register an uninstaller. Use Windows Settings → Apps instead.", MessageKind.Warning);
            return;
        }

        var size = app.HasSize ? $" It uses about {Format.Size(app.Size)}." : string.Empty;
        var ok = await _dialogs.ConfirmAsync(new ConfirmationRequest
        {
            Title = $"Uninstall {app.Name}?",
            Message = $"SpaceGuard will start the app's own uninstaller. Follow its steps to finish.{size}",
            Warnings = new[] { "Uninstalling removes the program. Your documents are not touched, but app settings may be." },
            ConfirmText = "Open uninstaller",
            IsDestructive = true,
            ModeDescription = "Handled by the app's uninstaller",
        });
        if (!ok) return;

        if (!_apps.LaunchUninstaller(app.Model, out var error))
        {
            await _dialogs.ShowMessageAsync("Couldn't start the uninstaller", error ?? "Unknown error.", MessageKind.Error);
            return;
        }

        _toasts.Show($"Uninstaller for {app.Name} started. SpaceGuard will look for leftovers when it finishes.", NotificationKind.Info);
        await FollowUninstallAsync(app);
    }

    /// <summary>Waits for the uninstaller to finish, then offers to clean what the app left behind.</summary>
    internal async Task FollowUninstallAsync(InstalledAppViewModel app)
    {
        app.IsUninstalling = true;
        app.Status = "Waiting for the uninstaller to finish…";
        try
        {
            if (!await _leftovers.WaitForRemovalAsync(app.Model, UninstallWaitTimeout, _lifetime.Token))
            {
                _toasts.Show($"{app.Name} is still installed. If you cancelled the uninstaller, nothing was changed.", NotificationKind.Info);
                return;
            }

            _all.Remove(app);
            UpdateTotals();
            ApplyFilter();

            app.Status = "Looking for leftovers…";
            var scan = await _leftovers.FindAsync(app.Model, _all.Select(a => a.Model).ToList(), _lifetime.Token);
            if (scan.IsEmpty)
            {
                _toasts.Show($"{app.Name} was removed cleanly. No leftovers found.", NotificationKind.Success);
                return;
            }

            var dialog = new LeftoversDialogViewModel(scan, _settings.Current.DryRunMode);
            if (!await _dialogs.ShowDialogAsync(dialog) || !await _guard.AuthorizeAsync()) return;

            var result = await _leftovers.RemoveAsync(app.Model, dialog.SelectedFolders, dialog.SelectedKeys, _lifetime.Token);
            _history.Add(new HistoryEntry
            {
                FreedBytes = result.FreedBytes,
                ItemsRemoved = result.RemovedFolders + result.RemovedKeys,
                ItemsFailed = result.Failed,
                Kind = "App leftovers",
                DryRun = result.DryRun,
                DurationSeconds = result.Files?.Duration.TotalSeconds ?? 0,
            });
            _toasts.Show(Summarize(app.Name, result), result.Failed > 0 ? NotificationKind.Warning : NotificationKind.Success);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _log.Error($"Leftover cleanup for {app.Name} failed.", ex);
            _toasts.Show($"Couldn't finish cleaning up after {app.Name}: {ex.Message}", NotificationKind.Error);
        }
        finally
        {
            app.IsUninstalling = false;
            app.Status = null;
        }
    }

    internal static string Summarize(string appName, LeftoverCleanResult r)
    {
        string V(string past) => r.DryRun ? $"would be {past}" : past;
        var parts = new List<string>();
        if (r.RemovedFolders > 0) parts.Add($"{r.RemovedFolders} {(r.RemovedFolders == 1 ? "folder" : "folders")} ({ByteSize.Format(r.FreedBytes)}) {V("moved to the Recycle Bin")}");
        if (r.RemovedKeys > 0) parts.Add($"{r.RemovedKeys} registry {(r.RemovedKeys == 1 ? "key" : "keys")} {V("removed")} (backup saved)");
        if (r.Failed > 0) parts.Add($"{r.Failed} couldn't be removed");
        var text = parts.Count == 0 ? $"Nothing was removed for {appName}." : $"{appName}: " + string.Join(", ", parts) + ".";
        return r.DryRun ? "Dry run. " + text : text;
    }

    [RelayCommand]
    private void ScanLeftovers() => _messenger.Send(new NavigateMessage(PageKey.SmartClean));

    private void UpdateTotals()
    {
        TotalCount = _all.Count;
        TotalBytes = _all.Sum(a => a.Size);
        UnknownSizeCount = _all.Count(a => !a.HasSize && !a.IsMeasured && a.HasLocation);
        var max = _all.Count == 0 ? 0 : _all.Max(a => a.Size);
        foreach (var a in _all) a.Ratio = max > 0 ? (double)a.Size / max : 0;
    }

    private void ApplyFilter()
    {
        var filtered = Filter(_all, SearchText, Sort);
        Apps.Clear();
        foreach (var a in filtered) Apps.Add(a);
        VisibleCount = Apps.Count;
    }

    internal static IEnumerable<InstalledAppViewModel> Filter(IEnumerable<InstalledAppViewModel> apps, string? search, AppSort sort)
    {
        var q = apps;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(a => a.Name.Contains(s, StringComparison.CurrentCultureIgnoreCase)
                             || (a.Publisher?.Contains(s, StringComparison.CurrentCultureIgnoreCase) ?? false));
        }

        return sort switch
        {
            AppSort.Name => q.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
            AppSort.InstallDate => q.OrderByDescending(a => a.InstallDate ?? DateTime.MinValue).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
            AppSort.Publisher => q.OrderBy(a => string.IsNullOrEmpty(a.Publisher) ? 1 : 0).ThenBy(a => a.Publisher, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => q.OrderByDescending(a => a.Size).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
        };
    }
}
