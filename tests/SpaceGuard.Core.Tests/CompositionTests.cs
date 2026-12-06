using Microsoft.Extensions.DependencyInjection;
using SpaceGuard.Core;
using SpaceGuard.Core.Models;
using SpaceGuard.ViewModels;
using SpaceGuard.ViewModels.Abstractions;

namespace SpaceGuard.Core.Tests;

/// <summary>
/// Mirrors the WPF app's container setup (App.ConfigureServices) with stand-ins for the
/// shell-only services, so a missing registration fails here instead of at app start.
/// </summary>
public class CompositionTests
{
    private sealed class StubPicker : IFilePickerService
    {
        public string? PickFolder(string title) => null;
        public string? SaveFile(string title, string filter, string defaultFileName) => null;
        public string? OpenFile(string title, string filter) => null;
    }

    private sealed class StubTheme : IThemeService
    {
        public void Apply(ThemeMode mode, string accentHex, AnimationLevel animations) { }
    }

    private sealed class StubNotifications : INotificationService
    {
        public void Notify(string title, string message, NotificationKind kind = NotificationKind.Info, NotificationButton? button = null) { }
    }

    private sealed class StubShell : IAppShell
    {
        public bool IsElevated => false;
        public bool IsWindowVisible => true;
        public void ShowMainWindow() { }
        public void RestartElevated() { }
        public void Exit() { }
    }

    private sealed class StubClipboard : IClipboardService
    {
        public void SetText(string text) { }
    }

    [Fact]
    public void Full_object_graph_is_resolvable()
    {
        var services = new ServiceCollection();
        services.AddSpaceGuardCore();
        services.AddSpaceGuardViewModels();
        services.AddSingleton<IThemeService, StubTheme>();
        services.AddSingleton<INotificationService, StubNotifications>();
        services.AddSingleton<IFilePickerService, StubPicker>();
        services.AddSingleton<IClipboardService, StubClipboard>();
        services.AddSingleton<IAppShell, StubShell>();

        // ValidateOnBuild checks every registration's constructor dependencies without instantiating anything.
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        Assert.NotNull(provider);
    }
}
