using System;
using System.Linq;
using System.Windows;
using SpaceGuard.Core.Utilities;
using SpaceGuard.ViewModels.Abstractions;

namespace SpaceGuard.App.Services;

public sealed class FilePickerService : IFilePickerService
{
    private static Window? Owner => Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;

    public string? PickFolder(string title)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = title, Multiselect = false };
        return Show(dialog) ? dialog.FolderName : null;
    }

    public string? SaveFile(string title, string filter, string defaultFileName)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Title = title, Filter = filter, FileName = defaultFileName, AddExtension = true, OverwritePrompt = true };
        return Show(dialog) ? dialog.FileName : null;
    }

    public string? OpenFile(string title, string filter)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        return Show(dialog) ? dialog.FileName : null;
    }

    private static bool Show(Microsoft.Win32.CommonDialog dialog) =>
        (Owner is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog()) == true;
}

public sealed class ClipboardService : IClipboardService
{
    public void SetText(string text)
    {
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException) { /* clipboard busy; ignore */ }
    }
}

public sealed class AppShell : IAppShell
{
    public bool IsElevated => ElevationHelper.IsElevated;

    public bool IsWindowVisible
    {
        get
        {
            var w = Application.Current?.MainWindow;
            return w is not null && w.IsVisible && w.WindowState != WindowState.Minimized;
        }
    }

    public void ShowMainWindow() => Application.Current?.Dispatcher.Invoke(() => (Application.Current as App)?.ShowMainWindow());

    public void RestartElevated()
    {
        if (ElevationHelper.TryRestartElevated(App.RestartedArgument))
            Exit();
    }

    public void Exit() => Application.Current?.Dispatcher.Invoke(() => (Application.Current as App)?.ExitApplication());
}
