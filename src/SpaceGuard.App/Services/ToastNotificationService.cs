using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Toolkit.Uwp.Notifications;
using SpaceGuard.Core;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.ViewModels.Abstractions;

namespace SpaceGuard.App.Services;

/// <summary>
/// Windows 10/11 toast notifications (Action Center, with buttons such as "Quick scan").
/// Falls back to the tray balloon when toasts are turned off in Settings or Windows refuses them.
/// </summary>
public sealed class ToastNotificationService : INotificationService
{
    private const string ActionKey = "action";

    private readonly TrayIconService _tray;
    private readonly ISettingsService _settings;
    private readonly ILogService _log;
    private readonly Dispatcher _dispatcher;
    private bool _available = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763);
    private bool _initialized;

    public ToastNotificationService(TrayIconService tray, ISettingsService settings, ILogService log)
    {
        _tray = tray;
        _settings = settings;
        _log = log;
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
    }

    /// <summary>Raised on the UI thread when a notification or one of its buttons is clicked. The argument is a <see cref="NotificationActions"/> value.</summary>
    public event EventHandler<string>? ActionInvoked;

    /// <summary>Hooks activation early so a click that launched the app is not missed.</summary>
    public void Initialize()
    {
        if (_initialized || !_available) return;
        _initialized = true;
        try
        {
            ToastNotificationManagerCompat.OnActivated += OnActivated;
        }
        catch (Exception ex)
        {
            _available = false;
            _log.Warn($"Windows notifications unavailable, using tray balloons: {ex.Message}");
        }
    }

    private static string? LogoPath
    {
        get
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "SpaceGuard.png");
            return File.Exists(path) ? path : null;
        }
    }

    public void Notify(string title, string message, NotificationKind kind = NotificationKind.Info, NotificationButton? button = null)
    {
        if (!_available || !_settings.Current.Notifications.UseWindowsNotifications)
        {
            _tray.Notify(title, message, kind, button);
            return;
        }

        try
        {
            Initialize();
            var builder = new ToastContentBuilder()
                .AddArgument(ActionKey, NotificationActions.Open)
                .AddText(Prefix(kind) + title)
                .AddText(message)
                .AddAttributionText(Brand.ProductBy);

            if (LogoPath is { } logo) builder.AddAppLogoOverride(new Uri(logo), ToastGenericAppLogoCrop.Circle);
            if (button is not null)
                builder.AddButton(new ToastButton().SetContent(button.Text).AddArgument(ActionKey, button.Action));
            builder.AddButton(new ToastButton().SetContent("Open SpaceGuard").AddArgument(ActionKey, NotificationActions.Open));

            builder.Show();
        }
        catch (Exception ex)
        {
            // E.g. notifications blocked by policy or the COM server failed to register: don't keep trying.
            _available = false;
            _log.Warn($"Couldn't show a Windows notification, falling back to tray balloons: {ex.Message}");
            _tray.Notify(title, message, kind, button);
        }
    }

    private static string Prefix(NotificationKind kind) => kind switch
    {
        NotificationKind.Warning => "⚠ ",
        NotificationKind.Error => "⛔ ",
        _ => string.Empty,
    };

    private void OnActivated(ToastNotificationActivatedEventArgsCompat e)
    {
        string action;
        try
        {
            var args = ToastArguments.Parse(e.Argument);
            action = args.TryGetValue(ActionKey, out var value) ? value : NotificationActions.Open;
        }
        catch (Exception ex)
        {
            _log.Warn($"Unreadable notification arguments: {ex.Message}");
            action = NotificationActions.Open;
        }
        _dispatcher.BeginInvoke(new Action(() => ActionInvoked?.Invoke(this, action)));
    }
}
