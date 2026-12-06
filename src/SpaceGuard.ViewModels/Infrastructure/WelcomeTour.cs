using CommunityToolkit.Mvvm.Messaging;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Services.Startup;
using SpaceGuard.ViewModels.Dialogs;

namespace SpaceGuard.ViewModels.Infrastructure;

public interface IWelcomeTour
{
    bool ShouldShow { get; }

    /// <summary>Shows the tour once per <see cref="WelcomeTourViewModel.CurrentVersion"/>.</summary>
    Task ShowIfNeededAsync();

    /// <summary>Shows the tour now (Settings → Replay welcome tour).</summary>
    Task ShowAsync();
}

public sealed class WelcomeTour : IWelcomeTour
{
    private readonly ISettingsService _settings;
    private readonly IAutoStartService _autoStart;
    private readonly IDialogService _dialogs;
    private readonly IMessenger _messenger;
    private readonly ILogService _log;

    public WelcomeTour(ISettingsService settings, IAutoStartService autoStart, IDialogService dialogs, IMessenger messenger, ILogService log)
    {
        _settings = settings;
        _autoStart = autoStart;
        _dialogs = dialogs;
        _messenger = messenger;
        _log = log;
    }

    public bool ShouldShow => _settings.Current.WelcomeTourVersion < WelcomeTourViewModel.CurrentVersion;

    public Task ShowIfNeededAsync() => ShouldShow ? ShowAsync() : Task.CompletedTask;

    public async Task ShowAsync()
    {
        var s = _settings.Current;
        bool autoStart;
        try
        {
            autoStart = _autoStart.IsEnabled;
        }
        catch (Exception ex)
        {
            _log.Warn($"Couldn't read the autostart state: {ex.Message}");
            autoStart = s.StartWithWindows;
        }

        var tour = new WelcomeTourViewModel(autoStart, s.Notifications.LowSpaceWarning, s.Notifications.UseWindowsNotifications, s.Updates.AutoCheck);
        await _dialogs.ShowDialogAsync(tour);

        if (tour.Finished && tour.StartWithWindows != autoStart)
        {
            try
            {
                _autoStart.SetEnabled(tour.StartWithWindows);
            }
            catch (Exception ex)
            {
                _log.Warn($"Couldn't change autostart from the welcome tour: {ex.Message}");
            }
        }

        _settings.Update(x =>
        {
            x.WelcomeTourVersion = WelcomeTourViewModel.CurrentVersion;
            if (!tour.Finished) return;
            x.StartWithWindows = tour.StartWithWindows;
            x.Notifications.LowSpaceWarning = tour.LowSpaceWarning;
            x.Notifications.UseWindowsNotifications = tour.WindowsNotifications;
            x.Updates.AutoCheck = tour.CheckForUpdates;
        });

        if (tour.Finished && tour.RunQuickScan)
        {
            _messenger.Send(new NavigateMessage(PageKey.SmartClean));
            _messenger.Send(new StartScanMessage(ScanMode.Quick));
        }
    }
}
