using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using SpaceGuard.App.Services;
using SpaceGuard.App.Themes;
using SpaceGuard.Core;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Scheduling;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.ViewModels;
using SpaceGuard.ViewModels.Abstractions;
using SpaceGuard.ViewModels.Infrastructure;

namespace SpaceGuard.App;

public partial class App : Application
{
    public const string MinimizedArgument = "--minimized";
    public const string RestartedArgument = "--restarted";

    private const string MutexName = @"Local\SpaceGuard.SingleInstance.5E0B7C2D";
    private const string ActivateEventName = @"Local\SpaceGuard.Activate.5E0B7C2D";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _activateEvent;
    private RegisteredWaitHandle? _activateRegistration;
    private ServiceProvider? _services;
    private TrayIconService? _tray;
    private MainWindow? _window;
    private bool _exiting;
    private bool _trayHintShown;

    public static IServiceProvider Services => ((App)Current)._services ?? throw new InvalidOperationException("Services not ready.");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        var scheduled = args.Contains(ScheduleService.ScheduledArgument, StringComparer.OrdinalIgnoreCase);
        var minimized = args.Contains(MinimizedArgument, StringComparer.OrdinalIgnoreCase);
        var restarted = args.Contains(RestartedArgument, StringComparer.OrdinalIgnoreCase);

        if (!scheduled && !AcquireSingleInstance(restarted))
        {
            Shutdown();
            return;
        }

        _services = ConfigureServices();
        HookExceptionHandlers();

        var settings = _services.GetRequiredService<ISettingsService>();
        var theme = _services.GetRequiredService<ThemeService>();
        theme.Apply(settings.Current.Theme, settings.Current.AccentColor, settings.Current.Animations);

        _tray = _services.GetRequiredService<TrayIconService>();
        _tray.Initialize();
        var toasts = _services.GetRequiredService<ToastNotificationService>();
        toasts.ActionInvoked += (_, action) => OnNotificationAction(action);
        toasts.Initialize();

        if (scheduled)
        {
            _ = RunScheduledAndExitAsync();
            return;
        }

        _tray.OpenRequested += (_, _) => ShowMainWindow();
        _tray.QuickScanRequested += (_, _) =>
        {
            ShowMainWindow();
            _services.GetRequiredService<MainViewModel>().QuickScanCommand.Execute(null);
        };
        _tray.SettingsRequested += (_, _) =>
        {
            ShowMainWindow();
            _services.GetRequiredService<MainViewModel>().OpenSettingsCommand.Execute(null);
        };
        _tray.ExitRequested += (_, _) => ExitApplication();

        _window = new MainWindow(_services.GetRequiredService<MainViewModel>(), theme);
        _window.Closing += OnMainWindowClosing;
        // First time the window is on screen (now, or later from the tray): offer the welcome tour.
        _window.ContentRendered += async (_, _) =>
        {
            try { await _services.GetRequiredService<MainViewModel>().ShowWelcomeIfNeededAsync(); }
            catch (Exception ex) { _services.GetRequiredService<ILogService>().Error("Welcome tour failed.", ex); }
        };
        MainWindow = _window;

        // Started with Windows: stay quietly in the tray when possible.
        if (minimized && settings.Current.ShowTrayIcon) _trayHintShown = true;
        else _window.Show();

        _services.GetRequiredService<BackgroundMonitor>().Start();
        _services.GetRequiredService<UpdatesViewModel>().StartAutomaticChecks();
        _services.GetRequiredService<ILogService>().Info($"SpaceGuard started (elevated: {SpaceGuard.Core.Utilities.ElevationHelper.IsElevated}).");
    }

    private static ServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();
        services.AddSpaceGuardCore();
        services.AddSpaceGuardViewModels();

        services.AddSingleton<ThemeService>();
        services.AddSingleton<IThemeService>(sp => sp.GetRequiredService<ThemeService>());
        services.AddSingleton<TrayIconService>();
        services.AddSingleton<ToastNotificationService>();
        services.AddSingleton<INotificationService>(sp => sp.GetRequiredService<ToastNotificationService>());
        services.AddSingleton<IFilePickerService, FilePickerService>();
        services.AddSingleton<IClipboardService, ClipboardService>();
        services.AddSingleton<IAppShell, AppShell>();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
    }

    // ------------------------------------------------------------------ single instance

    private bool AcquireSingleInstance(bool restarted)
    {
        _instanceMutex = new Mutex(true, MutexName, out var createdNew);
        if (!createdNew)
        {
            var acquired = false;
            if (restarted)
            {
                // The previous (non-elevated) instance is shutting down; wait for it.
                try { acquired = _instanceMutex.WaitOne(TimeSpan.FromSeconds(15)); }
                catch (AbandonedMutexException) { acquired = true; }
            }

            if (!acquired)
            {
                try
                {
                    using var existing = EventWaitHandle.OpenExisting(ActivateEventName);
                    existing.Set();
                }
                catch (WaitHandleCannotBeOpenedException)
                {
                    // The other instance has no window yet; nothing to activate.
                }
                _instanceMutex.Dispose();
                _instanceMutex = null;
                return false;
            }
        }

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        _activateRegistration = ThreadPool.RegisterWaitForSingleObject(_activateEvent,
            (_, _) => Dispatcher.BeginInvoke(new Action(ShowMainWindow)), null, Timeout.Infinite, executeOnlyOnce: false);
        return true;
    }

    // ------------------------------------------------------------------ notifications

    /// <summary>A Windows notification (or one of its buttons) was clicked.</summary>
    private void OnNotificationAction(string action)
    {
        if (_services is null || _exiting) return;
        ShowMainWindow();
        var main = _services.GetRequiredService<MainViewModel>();
        switch (action)
        {
            case NotificationActions.QuickScan:
                main.QuickScanCommand.Execute(null);
                break;
            case NotificationActions.SmartClean:
                _services.GetRequiredService<IMessenger>().Send(new NavigateMessage(PageKey.SmartClean));
                break;
            case NotificationActions.Settings:
                main.OpenSettingsCommand.Execute(null);
                break;
            case NotificationActions.Update:
                main.OpenAboutCommand.Execute(null);
                break;
        }
    }

    // ------------------------------------------------------------------ window lifetime

    public void ShowMainWindow()
    {
        if (_window is null || _exiting) return;
        if (!_window.IsVisible) _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        _window.Topmost = true;  // reliably bring to front
        _window.Topmost = false;
        _window.Focus();
    }

    private void OnMainWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_exiting || _services is null) return;
        var settings = _services.GetRequiredService<ISettingsService>().Current;
        if (settings.MinimizeToTray && settings.ShowTrayIcon && _tray?.IsVisible == true)
        {
            e.Cancel = true;
            _window?.Hide();
            if (!_trayHintShown)
            {
                _trayHintShown = true;
                _services.GetRequiredService<INotificationService>()
                    .Notify("SpaceGuard is still running", "It keeps an eye on free space from the tray. Right-click the icon to exit.");
            }
            return;
        }
        ExitApplication();
    }

    public void ExitApplication()
    {
        if (_exiting) return;
        _exiting = true;
        _window?.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _activateRegistration?.Unregister(null);
            _activateEvent?.Dispose();
            _tray?.Dispose();
            _services?.Dispose();
            if (_instanceMutex is not null)
            {
                try { _instanceMutex.ReleaseMutex(); }
                catch (ApplicationException) { /* not owned */ }
                _instanceMutex.Dispose();
            }
        }
        finally
        {
            base.OnExit(e);
        }
    }

    // ------------------------------------------------------------------ scheduled (headless) run

    private async Task RunScheduledAndExitAsync()
    {
        var log = _services!.GetRequiredService<ILogService>();
        try
        {
            log.Info("Scheduled run started.");
            using var cts = new CancellationTokenSource(TimeSpan.FromHours(1));
            await _services!.GetRequiredService<BackgroundMonitor>().RunScheduledAsync(cts.Token);
            await Task.Delay(TimeSpan.FromSeconds(8)); // give the notification balloon time to show
        }
        catch (Exception ex)
        {
            log.Error("Scheduled run failed.", ex);
        }
        finally
        {
            _exiting = true;
            Shutdown();
        }
    }

    // ------------------------------------------------------------------ errors

    private void HookExceptionHandlers()
    {
        var log = _services!.GetRequiredService<ILogService>();

        DispatcherUnhandledException += (_, e) =>
        {
            log.Error("Unhandled UI exception.", e.Exception);
            e.Handled = true;
            try
            {
                _services!.GetRequiredService<IToastService>().Show($"Something went wrong: {e.Exception.Message}", NotificationKind.Error);
            }
            catch (Exception)
            {
                // Never throw from the last-chance handler.
            }
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            log.Error("Unhandled exception (terminating: " + e.IsTerminating + ").", e.ExceptionObject as Exception);

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            log.Error("Unobserved task exception.", e.Exception);
            e.SetObserved();
        };
    }
}
