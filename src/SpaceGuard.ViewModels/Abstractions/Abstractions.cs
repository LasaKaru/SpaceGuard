using SpaceGuard.Core.Models;

namespace SpaceGuard.ViewModels.Abstractions;

/// <summary>Native file/folder pickers (implemented by the WPF shell).</summary>
public interface IFilePickerService
{
    string? PickFolder(string title);
    string? SaveFile(string title, string filter, string defaultFileName);
    string? OpenFile(string title, string filter);
}

/// <summary>Applies theme, accent colour and animation level to the running UI.</summary>
public interface IThemeService
{
    void Apply(ThemeMode mode, string accentHex, AnimationLevel animations);
}

public enum NotificationKind
{
    Info,
    Success,
    Warning,
    Error,
}

/// <summary>What a notification button (or a click on the notification) does.</summary>
public static class NotificationActions
{
    public const string Open = "open";
    public const string QuickScan = "quickscan";
    public const string SmartClean = "smartclean";
    public const string Settings = "settings";
    public const string Update = "update";
}

/// <summary>An action button on a Windows notification, e.g. "Quick scan".</summary>
public sealed record NotificationButton(string Text, string Action);

/// <summary>System notifications: Windows toasts, or tray balloons where toasts aren't available.</summary>
public interface INotificationService
{
    void Notify(string title, string message, NotificationKind kind = NotificationKind.Info, NotificationButton? button = null);
}

/// <summary>Application-level operations owned by the shell.</summary>
public interface IAppShell
{
    bool IsElevated { get; }
    bool IsWindowVisible { get; }
    void ShowMainWindow();
    void RestartElevated();
    void Exit();
}

public interface IClipboardService
{
    void SetText(string text);
}

/// <summary>Pages that do work when first shown.</summary>
public interface IPageViewModel
{
    Task OnNavigatedToAsync();
}

/// <summary>Pages that react to F5.</summary>
public interface IRefreshable
{
    Task RefreshAsync();
}
