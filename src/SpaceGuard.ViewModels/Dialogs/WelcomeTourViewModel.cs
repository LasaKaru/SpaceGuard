using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceGuard.Core;

namespace SpaceGuard.ViewModels.Dialogs;

public sealed partial class TourStep : ObservableObject
{
    public TourStep(int index, string icon, string title, string body, params string[] highlights)
    {
        Index = index;
        Icon = icon;
        Title = title;
        Body = body;
        Highlights = highlights;
    }

    public int Index { get; }
    public string Icon { get; }
    public string Title { get; }
    public string Body { get; }
    public IReadOnlyList<string> Highlights { get; }
    public bool HasHighlights => Highlights.Count > 0;

    [ObservableProperty] private bool _isCurrent;
}

/// <summary>First-run tour: what SpaceGuard does, how it keeps you safe, and a few quick settings.</summary>
public sealed partial class WelcomeTourViewModel : DialogViewModelBase
{
    /// <summary>Bump to show the tour again after a big update.</summary>
    public const int CurrentVersion = 1;

    public WelcomeTourViewModel(bool startWithWindows, bool lowSpaceWarning, bool windowsNotifications, bool checkForUpdates)
    {
        Steps = new[]
        {
            new TourStep(0, "Shield", "Welcome to SpaceGuard",
                "Safe, smart disk cleaning for Windows. Here's a 30-second look around.",
                "Nothing is deleted until you've seen exactly what and confirmed it.",
                "Your projects, documents and dev folders are protected automatically.",
                "Try dry-run mode any time to see what would happen without changing a thing."),
            new TourStep(1, "Sparkle", "Smart Clean",
                "Finds junk files: temp files, Windows Update leftovers, logs, crash dumps, browser and app caches.",
                "Quick Safe Scan only looks at items that are always safe to remove.",
                "Every category is labelled Safe, Review or Advanced.",
                "Opt-in privacy cleaning for browsing history, cookies and sessions."),
            new TourStep(2, "Chart", "See what's taking space",
                "Large Files, Duplicates, Space Map and Installed Apps show where your space went.",
                "Duplicates are matched by content, never by name.",
                "Uninstall an app and SpaceGuard offers to clean up what it left behind.",
                "Removed files go to the Recycle Bin, so you can change your mind."),
            new TourStep(3, "Speed", "Optimize",
                "Tidy startup apps, apply reversible tweaks and clean invalid registry entries.",
                "Every registry fix is backed up to a .reg file first, with one-click restore.",
                "Startup changes and tweaks can be undone from the same page."),
            new TourStep(4, "Settings", "Make it yours",
                "A few quick choices. You can change all of them later in Settings."),
        };
        _startWithWindows = startWithWindows;
        _lowSpaceWarning = lowSpaceWarning;
        _windowsNotifications = windowsNotifications;
        _checkForUpdates = checkForUpdates;
        UpdateCurrent();
    }

    public IReadOnlyList<TourStep> Steps { get; }
    public string ProductBy => Brand.ProductBy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(IsFirst), nameof(IsLast), nameof(IsSetupStep), nameof(NextText), nameof(ProgressText))]
    [NotifyCanExecuteChangedFor(nameof(BackCommand))]
    private int _index;

    public TourStep Current => Steps[Index];
    public bool IsFirst => Index == 0;
    public bool IsLast => Index == Steps.Count - 1;
    public bool IsSetupStep => IsLast;
    public string NextText => IsLast ? "Get started" : IsFirst ? "Show me around" : "Next";
    public string ProgressText => $"{Index + 1} of {Steps.Count}";

    // Quick settings on the last step.
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private bool _lowSpaceWarning;
    [ObservableProperty] private bool _windowsNotifications;
    [ObservableProperty] private bool _checkForUpdates;
    [ObservableProperty] private bool _runQuickScan = true;

    /// <summary>True when the tour was closed with "Get started" (settings should be applied).</summary>
    public bool Finished { get; private set; }

    partial void OnIndexChanged(int value) => UpdateCurrent();

    private void UpdateCurrent()
    {
        foreach (var s in Steps) s.IsCurrent = s.Index == Index;
    }

    [RelayCommand]
    private void Next()
    {
        if (IsLast)
        {
            Finished = true;
            Complete(true);
            return;
        }
        Index++;
    }

    private bool CanGoBack() => Index > 0;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back() => Index--;

    [RelayCommand]
    private void GoTo(TourStep? step)
    {
        if (step is not null) Index = step.Index;
    }

    /// <summary>"Skip tour": closes without changing settings.</summary>
    [RelayCommand]
    private void Skip() => Complete(false);
}
