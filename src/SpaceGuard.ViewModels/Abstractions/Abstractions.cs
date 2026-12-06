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

/// <summary>System notifications (tray balloons) for when the window is hidden.</summary>
public interface INotificationService
{
    void Notify(string title, string message, NotificationKind kind = NotificationKind.Info);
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
