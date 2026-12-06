using SpaceGuard.Core;
using SpaceGuard.Core.Services.Cleaning;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using SpaceGuard.Core.Models;
using SpaceGuard.ViewModels.Abstractions;
using SpaceGuard.ViewModels.Dialogs;
using SpaceGuard.ViewModels.Infrastructure;
using SpaceGuard.ViewModels.Pages;

namespace SpaceGuard.ViewModels;

public sealed record NavItemViewModel(PageKey Key, string Title, string Icon, string Shortcut);

public sealed partial class MainViewModel : ObservableObject, IRecipient<NavigateMessage>
{
    private readonly IReadOnlyDictionary<PageKey, object> _pages;
    private readonly IAppShell _shell;
    private readonly IMessenger _messenger;
    private readonly ISystemActionService _system;
    private readonly IWelcomeTour _welcomeTour;

    public MainViewModel(
        DashboardViewModel dashboard, SmartCleanViewModel smartClean, DuplicatesViewModel duplicates, LargeFilesViewModel largeFiles,
        SpaceMapViewModel spaceMap, AppsViewModel apps, OptimizeViewModel optimize, SafetyViewModel safety, SettingsViewModel settings,
        DialogHostViewModel dialogs, ToastService toasts, IAppShell shell, IMessenger messenger, ISystemActionService system,
        IWelcomeTour welcomeTour, UpdatesViewModel updates)
    {
        Updates = updates;
        _welcomeTour = welcomeTour;
        _system = system;
        Dialogs = dialogs;
        Toasts = toasts;
        _shell = shell;
        _messenger = messenger;
        SmartClean = smartClean;
        _pages = new Dictionary<PageKey, object>
        {
            [PageKey.Dashboard] = dashboard,
            [PageKey.SmartClean] = smartClean,
            [PageKey.Duplicates] = duplicates,
            [PageKey.LargeFiles] = largeFiles,
            [PageKey.SpaceMap] = spaceMap,
            [PageKey.Apps] = apps,
            [PageKey.Optimize] = optimize,
            [PageKey.Safety] = safety,
            [PageKey.Settings] = settings,
        };

        NavItems = new List<NavItemViewModel>
        {
            new(PageKey.Dashboard, "Dashboard", "Home", "Ctrl+1"),
            new(PageKey.SmartClean, "Smart Clean", "Sparkle", "Ctrl+2"),
            new(PageKey.Duplicates, "Duplicates", "Copy", "Ctrl+3"),
            new(PageKey.LargeFiles, "Large Files", "LargeFile", "Ctrl+4"),
            new(PageKey.SpaceMap, "Space Map", "Chart", "Ctrl+5"),
            new(PageKey.Apps, "Installed Apps", "App", "Ctrl+6"),
            new(PageKey.Optimize, "Optimize", "Speed", "Ctrl+7"),
            new(PageKey.Safety, "Safety Center", "Shield", "Ctrl+8"),
        };
        SettingsItem = new NavItemViewModel(PageKey.Settings, "Settings", "Settings", "Ctrl+9");
        AllNavItems = NavItems.Append(SettingsItem).ToList();

        messenger.Register(this);
        _selectedNavItem = NavItems[0];
        _currentPage = dashboard;
        _ = dashboard.OnNavigatedToAsync();
    }

    public IReadOnlyList<NavItemViewModel> NavItems { get; }
    public NavItemViewModel SettingsItem { get; }
    /// <summary>Pages plus Settings, for a single sidebar list (Settings is docked at the bottom).</summary>
    public IReadOnlyList<NavItemViewModel> AllNavItems { get; }
    public DialogHostViewModel Dialogs { get; }
    public UpdatesViewModel Updates { get; }
    public ToastService Toasts { get; }
    public SmartCleanViewModel SmartClean { get; }
    public bool IsElevated => _shell.IsElevated;
    public string ProductBy => Brand.ProductBy;

    [RelayCommand]
    private void OpenWebsite() => _system.OpenUri(Brand.Website);

    /// <summary>Settings → About &amp; support.</summary>
    [RelayCommand]
    private void OpenAbout() => Navigate(PageKey.Settings);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSettingsSelected))]
    private NavItemViewModel? _selectedNavItem;

    [ObservableProperty] private object _currentPage;

    public bool IsSettingsSelected => SelectedNavItem?.Key == PageKey.Settings;

    partial void OnSelectedNavItemChanged(NavItemViewModel? value)
    {
        if (value is null) return;
        var page = _pages[value.Key];
        CurrentPage = page;
        if (page is IPageViewModel p) _ = p.OnNavigatedToAsync();
    }

    public void Receive(NavigateMessage message) => Navigate(message.Page);

    [RelayCommand]
    private void Navigate(PageKey page)
    {
        SelectedNavItem = page == PageKey.Settings ? SettingsItem : NavItems.First(n => n.Key == page);
    }

    [RelayCommand]
    private void OpenSettings() => Navigate(PageKey.Settings);

    /// <summary>Called once the main window is first on screen.</summary>
    public Task ShowWelcomeIfNeededAsync() => _welcomeTour.ShowIfNeededAsync();

    [RelayCommand]
    private Task RefreshCurrent() => CurrentPage is IRefreshable r ? r.RefreshAsync() : Task.CompletedTask;

    [RelayCommand]
    private void QuickScan()
    {
        Navigate(PageKey.SmartClean);
        _messenger.Send(new StartScanMessage(ScanMode.Quick));
    }

    [RelayCommand]
    private void RestartAsAdmin() => _shell.RestartElevated();

    [RelayCommand]
    private void CloseDialog() => Dialogs.Current?.Cancel();
}
