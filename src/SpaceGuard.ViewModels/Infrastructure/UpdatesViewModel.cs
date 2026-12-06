using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceGuard.Core;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Services.Updates;
using SpaceGuard.Core.Utilities;
using SpaceGuard.ViewModels.Abstractions;

namespace SpaceGuard.ViewModels.Infrastructure;

/// <summary>
/// "Check for updates": state shown in Settings › About and the sidebar badge, plus the quiet daily
/// background check that sends one notification per new release. Nothing is downloaded automatically;
/// the download link opens in the browser.
/// </summary>
public sealed partial class UpdatesViewModel : ObservableObject, IDisposable
{
    private readonly IUpdateService _updates;
    private readonly ISettingsService _settings;
    private readonly INotificationService _notifications;
    private readonly ISystemActionService _system;
    private readonly IToastService _toasts;
    private readonly ILogService _log;
    private readonly CancellationTokenSource _cts = new();
    private string? _notifiedVersion;

    public UpdatesViewModel(IUpdateService updates, ISettingsService settings, INotificationService notifications, ISystemActionService system,
        IToastService toasts, ILogService log)
    {
        _updates = updates;
        _settings = settings;
        _notifications = notifications;
        _system = system;
        _toasts = toasts;
        _log = log;
        _autoCheck = settings.Current.Updates.AutoCheck;
        _statusText = LastCheckedText();
    }

    /// <summary>Delay before the first automatic check, and how often to look whether one is due.</summary>
    internal TimeSpan StartupDelay { get; set; } = TimeSpan.FromSeconds(45);
    internal TimeSpan PollInterval { get; set; } = TimeSpan.FromHours(3);

    public string CurrentVersion => _updates.CurrentVersion;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCheck))]
    [NotifyCanExecuteChangedFor(nameof(CheckNowCommand))]
    private bool _isChecking;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LatestVersion), nameof(LatestTitle), nameof(LatestNotes), nameof(HasNotes), nameof(DownloadText), nameof(PublishedText))]
    private ReleaseInfo? _latest;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBadge))]
    private bool _isUpdateAvailable;

    [ObservableProperty] private string _statusText;
    [ObservableProperty] private bool _autoCheck;

    public bool CanCheck => !IsChecking;
    public bool ShowBadge => IsUpdateAvailable && Latest is not null && !_updates.IsSkipped(Latest.Version);
    public string? LatestVersion => Latest?.Version;
    public string? LatestTitle => Latest?.Title;
    public string? LatestNotes => Latest?.Notes is { Length: > 1200 } n ? n[..1200].TrimEnd() + "…" : Latest?.Notes;
    public bool HasNotes => !string.IsNullOrWhiteSpace(Latest?.Notes);
    public string? PublishedText => Latest?.Published is { } d ? $"Released {d:d MMM yyyy}" : null;
    public string DownloadText => Latest?.DownloadUrl is null ? "Open release page"
        : Latest.DownloadBytes > 0 ? $"Download ({ByteSize.Format(Latest.DownloadBytes)})" : "Download";

    partial void OnAutoCheckChanged(bool value) => _settings.Update(s => s.Updates.AutoCheck = value);

    /// <summary>Starts the background loop: one check shortly after launch if due, then whenever a day has passed.</summary>
    public void StartAutomaticChecks() => _ = AutoLoopAsync(_cts.Token);

    private async Task AutoLoopAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(StartupDelay, ct).ConfigureAwait(true);
            while (!ct.IsCancellationRequested)
            {
                if (_updates.IsAutoCheckDue && !IsChecking) await CheckAsync(manual: false, ct).ConfigureAwait(true);
                await Task.Delay(PollInterval, ct).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private Task CheckNowAsync() => CheckAsync(manual: true, _cts.Token);

    internal async Task CheckAsync(bool manual, CancellationToken ct)
    {
        if (IsChecking) return;
        IsChecking = true;
        StatusText = "Checking GitHub for a newer version…";
        try
        {
            var result = await _updates.CheckAsync(ct);
            Apply(result);

            if (manual)
            {
                if (result.Status == UpdateStatus.Failed) _toasts.Show(StatusText, NotificationKind.Warning);
                else if (!result.IsUpdateAvailable) _toasts.Show(StatusText, NotificationKind.Success);
            }
            else if (result.IsUpdateAvailable && result.Latest is { } latest && !_updates.IsSkipped(latest.Version) && _notifiedVersion != latest.Version)
            {
                _notifiedVersion = latest.Version;
                _notifications.Notify($"{Brand.Product} {latest.Version} is available",
                    $"You have {CurrentVersion}. See what's new and download it from GitHub.",
                    NotificationKind.Info, new NotificationButton("See what's new", NotificationActions.Update));
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = LastCheckedText();
        }
        catch (Exception ex)
        {
            _log.Error("Update check failed.", ex);
            StatusText = "Couldn't check for updates.";
        }
        finally
        {
            IsChecking = false;
        }
    }

    internal void Apply(UpdateCheckResult result)
    {
        Latest = result.Latest;
        IsUpdateAvailable = result.IsUpdateAvailable;
        StatusText = result.Status switch
        {
            UpdateStatus.UpdateAvailable => $"Version {result.Latest!.Version} is available. You have {result.CurrentVersion}.",
            UpdateStatus.UpToDate => $"You're up to date ({result.CurrentVersion}).",
            UpdateStatus.NoReleases => "No releases have been published yet. You have the latest build.",
            _ => result.Error ?? "Couldn't check for updates.",
        };
        OnPropertyChanged(nameof(ShowBadge));
    }

    private string LastCheckedText()
    {
        var last = _settings.Current.Updates.LastCheck;
        return last is null ? $"Version {CurrentVersion}" : $"Version {CurrentVersion} · last checked {last:d MMM yyyy, HH:mm}";
    }

    [RelayCommand]
    private void Download()
    {
        var url = Latest?.DownloadUrl ?? Latest?.PageUrl ?? Brand.ReleasesPage;
        _system.OpenUri(url);
    }

    [RelayCommand]
    private void OpenReleasePage() => _system.OpenUri(Latest?.PageUrl ?? Brand.ReleasesPage);

    [RelayCommand]
    private void SkipVersion()
    {
        if (Latest is null) return;
        _updates.Skip(Latest.Version);
        OnPropertyChanged(nameof(ShowBadge));
        _toasts.Show($"You won't be reminded about {Latest.Version}. Newer versions will still show up.", NotificationKind.Info);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
