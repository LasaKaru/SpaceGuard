using SpaceGuard.Core;
using SpaceGuard.Core.Services.Duplicates;
using System.Collections.ObjectModel;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Services.Drives;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Scanning;
using SpaceGuard.Core.Services.Scheduling;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Services.Startup;
using SpaceGuard.ViewModels.Abstractions;
using SpaceGuard.ViewModels.Dialogs;
using SpaceGuard.ViewModels.Infrastructure;
using SpaceGuard.ViewModels.Items;

namespace SpaceGuard.ViewModels.Pages;

public sealed record AccentPreset(string Name, string Hex);

public sealed partial class CategoryToggleViewModel : ObservableObject
{
    private readonly Action<CategoryToggleViewModel> _changed;

    public CategoryToggleViewModel(CategoryInfo info, bool isEnabled, Action<CategoryToggleViewModel> changed)
    {
        Info = info;
        _isEnabled = isEnabled;
        _changed = changed;
    }

    public CategoryInfo Info { get; }
    public string Name => Info.Name;

    [ObservableProperty] private bool _isEnabled;

    partial void OnIsEnabledChanged(bool value) => _changed(this);
}

public sealed partial class SettingsViewModel : ObservableObject, IPageViewModel
{
    private readonly ISettingsService _settings;
    private readonly IThemeService _themeService;
    private readonly IScheduleService _schedule;
    private readonly IAutoStartService _autoStart;
    private readonly IDriveService _drives;
    private readonly IScanService _scan;
    private readonly IDialogService _dialogs;
    private readonly IFilePickerService _files;
    private readonly IToastService _toasts;
    private readonly ISystemActionService _system;
    private readonly ILogService _log;
    private readonly IMessenger _messenger;
    private bool _loading;

    private readonly IFileHashCache _hashCache;
    private readonly IClipboardService _clipboard;

    private readonly INotificationService _notifications;
    private readonly IWelcomeTour _welcomeTour;

    /// <summary>About › Updates.</summary>
    public UpdatesViewModel Updates { get; }

    public SettingsViewModel(ISettingsService settings, IThemeService theme, IScheduleService schedule, IAutoStartService autoStart,
        IDriveService drives, IScanService scan, IDialogService dialogs, IFilePickerService files, IToastService toasts,
        ISystemActionService system, ILogService log, IMessenger messenger, IFileHashCache hashCache, IClipboardService clipboard,
        INotificationService notifications, IWelcomeTour welcomeTour, UpdatesViewModel updates)
    {
        Updates = updates;
        _welcomeTour = welcomeTour;
        _notifications = notifications;
        _hashCache = hashCache;
        _clipboard = clipboard;
        _settings = settings;
        _themeService = theme;
        _schedule = schedule;
        _autoStart = autoStart;
        _drives = drives;
        _scan = scan;
        _dialogs = dialogs;
        _files = files;
        _toasts = toasts;
        _system = system;
        _log = log;
        _messenger = messenger;
        Load();
    }

    public IReadOnlyList<EnumOption<ThemeMode>> ThemeOptions { get; } = new List<EnumOption<ThemeMode>>
    {
        new(ThemeMode.System, "Use Windows setting"),
        new(ThemeMode.Dark, "Dark"),
        new(ThemeMode.Light, "Light"),
    };

    public IReadOnlyList<EnumOption<AnimationLevel>> AnimationOptions { get; } = new List<EnumOption<AnimationLevel>>
    {
        new(AnimationLevel.Full, "Full", "All transitions and celebrations"),
        new(AnimationLevel.Reduced, "Reduced", "Short, subtle transitions only"),
        new(AnimationLevel.Off, "Off", "No motion (accessibility)"),
    };

    public IReadOnlyList<EnumOption<string>> LanguageOptions { get; } = new List<EnumOption<string>>
    {
        new("en", "English"),
        new("si", "සිංහල (Sinhala) — coming soon"),
    };

    public IReadOnlyList<EnumOption<ScheduleFrequency>> FrequencyOptions { get; } = new List<EnumOption<ScheduleFrequency>>
    {
        new(ScheduleFrequency.Daily, "Every day"),
        new(ScheduleFrequency.Weekly, "Every week"),
        new(ScheduleFrequency.Monthly, "Every month"),
    };

    public IReadOnlyList<EnumOption<DayOfWeek>> DayOptions { get; } =
        Enum.GetValues<DayOfWeek>().Select(d => new EnumOption<DayOfWeek>(d, d.ToString())).ToList();

    public IReadOnlyList<EnumOption<int>> HourOptions { get; } =
        Enumerable.Range(0, 24).Select(h => new EnumOption<int>(h, $"{h:00}:00")).ToList();

    public IReadOnlyList<EnumOption<ScheduleAction>> ScheduleActionOptions { get; } = new List<EnumOption<ScheduleAction>>
    {
        new(ScheduleAction.ScanAndNotify, "Scan and notify me", "Nothing is deleted automatically"),
        new(ScheduleAction.CleanSafeCategories, "Clean safe categories automatically", "Temp files, caches and logs only — never your files"),
    };

    public IReadOnlyList<AccentPreset> AccentPresets { get; } = new List<AccentPreset>
    {
        new("Blue", "#3B82F6"),
        new("Indigo", "#6366F1"),
        new("Violet", "#8B5CF6"),
        new("Sky", "#0EA5E9"),
        new("Teal", "#14B8A6"),
        new("Emerald", "#10B981"),
        new("Amber", "#F59E0B"),
        new("Rose", "#F43F5E"),
    };

    public ObservableCollection<DriveViewModel> DefaultDrives { get; } = new();
    public ObservableCollection<CategoryToggleViewModel> BrowserToggles { get; } = new();

    public string Version => Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0.0";

    [ObservableProperty] private ThemeMode _theme;
    [ObservableProperty] private string _accentColor = "#3B82F6";
    [ObservableProperty] private AnimationLevel _animations;
    [ObservableProperty] private string _language = "en";

    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private bool _minimizeToTray;
    [ObservableProperty] private bool _showTrayIcon;

    [ObservableProperty] private bool _notifyOnClean;
    [ObservableProperty] private bool _useWindowsNotifications;
    [ObservableProperty] private bool _notifyOnSchedule;
    [ObservableProperty] private bool _lowSpaceWarning;
    [ObservableProperty] private int _lowSpaceThreshold;

    [ObservableProperty] private bool _scheduleEnabled;
    [ObservableProperty] private ScheduleFrequency _scheduleFrequency;
    [ObservableProperty] private DayOfWeek _scheduleDay;
    [ObservableProperty] private int _scheduleDayOfMonth;
    [ObservableProperty] private int _scheduleHour;
    [ObservableProperty] private ScheduleAction _scheduleAction;
    [ObservableProperty] private bool _useTaskScheduler;
    [ObservableProperty] private string _nextRunText = string.Empty;
    [ObservableProperty] private bool _scheduleDirty;

    public bool IsWeekly => ScheduleFrequency == ScheduleFrequency.Weekly;
    public bool IsMonthly => ScheduleFrequency == ScheduleFrequency.Monthly;

    public Task OnNavigatedToAsync()
    {
        Load();
        return Task.CompletedTask;
    }

    private void Load()
    {
        _loading = true;
        var s = _settings.Current;
        Theme = s.Theme;
        AccentColor = s.AccentColor;
        Animations = s.Animations;
        Language = s.Language;
        StartWithWindows = _autoStart.IsEnabled;
        MinimizeToTray = s.MinimizeToTray;
        ShowTrayIcon = s.ShowTrayIcon;
        NotifyOnClean = s.Notifications.OnCleanComplete;
        UseWindowsNotifications = s.Notifications.UseWindowsNotifications;
        NotifyOnSchedule = s.Notifications.OnScheduledScan;
        LowSpaceWarning = s.Notifications.LowSpaceWarning;
        LowSpaceThreshold = s.Notifications.LowSpaceThresholdPercent;

        ScheduleEnabled = s.Schedule.Enabled;
        ScheduleFrequency = s.Schedule.Frequency;
        ScheduleDay = s.Schedule.DayOfWeek;
        ScheduleDayOfMonth = s.Schedule.DayOfMonth;
        ScheduleHour = s.Schedule.Hour;
        ScheduleAction = s.Schedule.Action;
        UseTaskScheduler = s.Schedule.UseTaskScheduler;
        ScheduleDirty = false;
        UpdateNextRun();

        DefaultDrives.Clear();
        foreach (var d in _drives.GetDrives())
        {
            var vm = new DriveViewModel(d, s.DefaultDrives.Count == 0 ? d.IsSystemDrive : s.DefaultDrives.Contains(d.RootPath, StringComparer.OrdinalIgnoreCase));
            vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DriveViewModel.IsSelected)) SaveDefaultDrives(); };
            DefaultDrives.Add(vm);
        }

        BrowserToggles.Clear();
        foreach (var c in _scan.Categories.Where(c => c.Group is CategoryGroup.Browsers or CategoryGroup.Apps or CategoryGroup.Privacy))
            BrowserToggles.Add(new CategoryToggleViewModel(c, !s.DisabledCategories.Contains(c.Id), OnBrowserToggled));
        _loading = false;
    }

    private void Save(Action<AppSettings> mutate)
    {
        if (!_loading) _settings.Update(mutate);
    }

    private void ApplyTheme()
    {
        if (!_loading) _themeService.Apply(Theme, AccentColor, Animations);
    }

    partial void OnThemeChanged(ThemeMode value) { Save(s => s.Theme = value); ApplyTheme(); }
    partial void OnAccentColorChanged(string value) { Save(s => s.AccentColor = value); ApplyTheme(); }
    partial void OnAnimationsChanged(AnimationLevel value) { Save(s => s.Animations = value); ApplyTheme(); }

    partial void OnLanguageChanged(string value)
    {
        if (_loading) return;
        if (value != "en")
        {
            _toasts.Show("Sinhala is coming in a future update. SpaceGuard will stay in English for now.");
            _loading = true;
            Language = "en";
            _loading = false;
            return;
        }
        Save(s => s.Language = value);
    }

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (_loading) return;
        try
        {
            _autoStart.SetEnabled(value);
            Save(s => s.StartWithWindows = value);
        }
        catch (Exception ex)
        {
            _toasts.Show($"Couldn't change startup setting: {ex.Message}", NotificationKind.Error);
        }
    }

    partial void OnMinimizeToTrayChanged(bool value) => Save(s => s.MinimizeToTray = value);
    partial void OnShowTrayIconChanged(bool value) => Save(s => s.ShowTrayIcon = value);
    partial void OnNotifyOnCleanChanged(bool value) => Save(s => s.Notifications.OnCleanComplete = value);
    partial void OnUseWindowsNotificationsChanged(bool value) => Save(s => s.Notifications.UseWindowsNotifications = value);

    [RelayCommand]
    private async Task ReplayTourAsync()
    {
        await _welcomeTour.ShowAsync();
        Load();
    }

    [RelayCommand]
    private void TestNotification() =>
        _notifications.Notify("SpaceGuard notifications are on", "This is how SpaceGuard lets you know about low space and finished cleanups.",
            NotificationKind.Success, new NotificationButton("Quick scan", NotificationActions.QuickScan));
    partial void OnNotifyOnScheduleChanged(bool value) => Save(s => s.Notifications.OnScheduledScan = value);
    partial void OnLowSpaceWarningChanged(bool value) => Save(s => s.Notifications.LowSpaceWarning = value);
    partial void OnLowSpaceThresholdChanged(int value) => Save(s => s.Notifications.LowSpaceThresholdPercent = Math.Clamp(value, 1, 50));

    partial void OnScheduleEnabledChanged(bool value) => MarkScheduleDirty();
    partial void OnScheduleFrequencyChanged(ScheduleFrequency value)
    {
        OnPropertyChanged(nameof(IsWeekly));
        OnPropertyChanged(nameof(IsMonthly));
        MarkScheduleDirty();
    }
    partial void OnScheduleDayChanged(DayOfWeek value) => MarkScheduleDirty();
    partial void OnScheduleDayOfMonthChanged(int value) => MarkScheduleDirty();
    partial void OnScheduleHourChanged(int value) => MarkScheduleDirty();
    partial void OnScheduleActionChanged(ScheduleAction value) => MarkScheduleDirty();
    partial void OnUseTaskSchedulerChanged(bool value) => MarkScheduleDirty();

    private void MarkScheduleDirty()
    {
        if (_loading) return;
        ScheduleDirty = true;
        UpdateNextRun();
    }

    private ScheduleSettings BuildSchedule() => new()
    {
        Enabled = ScheduleEnabled,
        Frequency = ScheduleFrequency,
        DayOfWeek = ScheduleDay,
        DayOfMonth = Math.Clamp(ScheduleDayOfMonth, 1, 28),
        Hour = ScheduleHour,
        Action = ScheduleAction,
        UseTaskScheduler = UseTaskScheduler,
        LastRun = _settings.Current.Schedule.LastRun,
    };

    private void UpdateNextRun()
    {
        var next = _schedule.GetNextRun(BuildSchedule(), DateTime.Now);
        NextRunText = next is null ? "Automatic scans are off." : $"Next run: {next:dddd, MMM d 'at' HH:mm}";
    }

    [RelayCommand]
    private async Task SaveScheduleAsync()
    {
        var schedule = BuildSchedule();
        if (schedule.Enabled && schedule.Action == ScheduleAction.CleanSafeCategories && _settings.Current.Schedule.Action != ScheduleAction.CleanSafeCategories)
        {
            var ok = await _dialogs.ConfirmAsync(new ConfirmationRequest
            {
                Title = "Allow automatic cleaning?",
                Message = "On schedule, SpaceGuard will remove items from Safe categories only (temporary files, caches, logs, crash dumps) without asking each time. " +
                          "Your files, Recycle Bin, Downloads and every protected folder are never touched. You can switch back to \"Scan and notify\" at any time.",
                RequireAcknowledgement = true,
                AcknowledgementText = "I authorize scheduled cleaning of Safe categories.",
                ConfirmText = "Allow",
                IsDestructive = false,
            });
            if (!ok) return;
        }

        _settings.Update(s => s.Schedule = schedule);
        var (success, message) = await _schedule.SyncTaskSchedulerAsync(schedule);
        ScheduleDirty = false;
        UpdateNextRun();
        _toasts.Show(schedule.Enabled ? (success ? "Schedule saved." : message) : "Automatic scans turned off.", success ? NotificationKind.Success : NotificationKind.Warning);
    }

    private void SaveDefaultDrives()
    {
        if (_loading) return;
        var drives = DefaultDrives.Where(d => d.IsSelected).Select(d => d.RootPath).ToList();
        Save(s => s.DefaultDrives = drives);
    }

    private void OnBrowserToggled(CategoryToggleViewModel toggle) =>
        Save(s =>
        {
            s.DisabledCategories.Remove(toggle.Info.Id);
            if (!toggle.IsEnabled) s.DisabledCategories.Add(toggle.Info.Id);
        });

    [RelayCommand]
    private void SetAnimations(AnimationLevel level) => Animations = level;

    [RelayCommand]
    private void SetScheduleAction(ScheduleAction action) => ScheduleAction = action;

    [RelayCommand]
    private void SelectAccent(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex)) AccentColor = hex;
    }

    [RelayCommand]
    private void Export()
    {
        var path = _files.SaveFile("Export settings", "SpaceGuard settings (*.json)|*.json", "SpaceGuard settings.json");
        if (path is null) return;
        try
        {
            _settings.Export(path);
            _toasts.Show("Settings exported (your password is never included).", NotificationKind.Success);
        }
        catch (Exception ex)
        {
            _toasts.Show($"Export failed: {ex.Message}", NotificationKind.Error);
        }
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        var path = _files.OpenFile("Import settings", "SpaceGuard settings (*.json)|*.json");
        if (path is null) return;
        try
        {
            _settings.Import(path);
            Load();
            _themeService.Apply(Theme, AccentColor, Animations);
            _messenger.Send(new ProtectionChangedMessage());
            _toasts.Show("Settings imported.", NotificationKind.Success);
        }
        catch (Exception ex)
        {
            _log.Error("Import failed.", ex);
            await _dialogs.ShowMessageAsync("Import failed", "That file doesn't look like SpaceGuard settings. Nothing was changed.", MessageKind.Error, ex.Message);
        }
    }

    [RelayCommand]
    private async Task ResetAsync()
    {
        if (!await _dialogs.AskAsync("Reset all settings?", "Theme, schedule and protection rules go back to defaults. Your cleaning history and password are kept.", "Reset", destructive: true)) return;
        _settings.ResetToDefaults();
        Load();
        _themeService.Apply(Theme, AccentColor, Animations);
        _messenger.Send(new ProtectionChangedMessage());
        _toasts.Show("Settings reset.", NotificationKind.Success);
    }

    [RelayCommand]
    private void OpenLogs() => _system.OpenInExplorer(_log.LogFolder);

    [RelayCommand]
    private void OpenDataFolder() => _system.OpenInExplorer(_settings.DataFolder);

    // ------------------------------------------------------------------ About & support

    public string Company => Brand.Company;
    public string Website => Brand.Website.Replace("https://", string.Empty).TrimEnd('/');
    public string SupportEmail => Brand.SupportEmail;
    public string CopyrightText => $"© {DateTime.Now.Year} {Brand.Company}. All rights reserved.";

    public IReadOnlyList<CreditItem> Credits { get; } = new List<CreditItem>
    {
        new("CommunityToolkit.Mvvm", "MVVM source generators", "MIT"),
        new("Microsoft.Extensions.DependencyInjection", "Dependency injection", "MIT"),
        new("Microsoft.Toolkit.Uwp.Notifications", "Windows notifications", "MIT"),
        new("System.IO.Hashing", "XxHash64 / XxHash128 for duplicate detection", "MIT"),
        new("System.Management", "Disk health (WMI)", "MIT"),
        new(".NET 8 & WPF", "Runtime and UI framework", "MIT"),
    };

    [RelayCommand]
    private void OpenWebsite() => _system.OpenUri(Brand.Website);

    [RelayCommand]
    private void EmailSupport() => _system.OpenUri(Brand.SupportMailto(Version));

    [RelayCommand]
    private void EmailDevelopment() => _system.OpenUri(Brand.DevelopmentMailto());

    [RelayCommand]
    private void CopySupportEmail()
    {
        _clipboard.SetText(Brand.SupportEmail);
        _toasts.Show($"{Brand.SupportEmail} copied.", NotificationKind.Success);
    }

    [RelayCommand]
    private void ClearHashCache()
    {
        var count = _hashCache.Count;
        _hashCache.Clear();
        _toasts.Show(count == 0 ? "The duplicate cache was already empty." : $"Cleared {count:N0} remembered file hashes.", NotificationKind.Info);
    }
}

public sealed record CreditItem(string Name, string Purpose, string License);
