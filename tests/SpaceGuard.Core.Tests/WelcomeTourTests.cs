using CommunityToolkit.Mvvm.Messaging;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Startup;
using SpaceGuard.ViewModels.Dialogs;
using SpaceGuard.ViewModels.Infrastructure;

namespace SpaceGuard.Core.Tests;

public class WelcomeTourTests
{
    private sealed class FakeAutoStart : IAutoStartService
    {
        public bool IsEnabled { get; set; }
        public void SetEnabled(bool enabled) => IsEnabled = enabled;
    }

    public sealed class Recorder : IRecipient<NavigateMessage>, IRecipient<StartScanMessage>
    {
        public List<object> Messages { get; } = new();
        public void Receive(NavigateMessage message) => Messages.Add(message);
        public void Receive(StartScanMessage message) => Messages.Add(message);
    }

    [Fact]
    public async Task Steps_navigate_and_finish()
    {
        var tour = new WelcomeTourViewModel(false, true, true, true);
        Assert.True(tour.IsFirst);
        Assert.False(tour.BackCommand.CanExecute(null));
        Assert.Equal("Show me around", tour.NextText);
        Assert.True(tour.Steps[0].IsCurrent);

        tour.NextCommand.Execute(null);
        Assert.Equal(1, tour.Index);
        Assert.True(tour.Steps[1].IsCurrent);
        Assert.False(tour.Steps[0].IsCurrent);
        Assert.True(tour.BackCommand.CanExecute(null));

        tour.GoToCommand.Execute(tour.Steps[^1]);
        Assert.True(tour.IsLast);
        Assert.True(tour.IsSetupStep);
        Assert.Equal("Get started", tour.NextText);
        Assert.False(tour.Completion.IsCompleted);

        tour.NextCommand.Execute(null);
        Assert.True(tour.Finished);
        Assert.True(await tour.Completion);
    }

    [Fact]
    public async Task Shown_once_and_applies_choices()
    {
        using var tmp = new TempDir();
        var settings = new MemorySettings(tmp.Path);
        var autoStart = new FakeAutoStart();
        var messenger = new WeakReferenceMessenger();
        var recorder = new Recorder();
        messenger.RegisterAll(recorder);
        var dialogs = new FakeDialogs
        {
            OnDialog = d =>
            {
                var t = (WelcomeTourViewModel)d;
                t.GoToCommand.Execute(t.Steps[^1]);
                t.StartWithWindows = true;
                t.CheckForUpdates = false;
                t.WindowsNotifications = false;
                t.NextCommand.Execute(null);
            },
        };
        var welcome = new WelcomeTour(settings, autoStart, dialogs, messenger, NullLogService.Instance);

        Assert.True(welcome.ShouldShow);
        await welcome.ShowIfNeededAsync();

        Assert.Equal(WelcomeTourViewModel.CurrentVersion, settings.Current.WelcomeTourVersion);
        Assert.True(autoStart.IsEnabled);
        Assert.True(settings.Current.StartWithWindows);
        Assert.False(settings.Current.Updates.AutoCheck);
        Assert.False(settings.Current.Notifications.UseWindowsNotifications);
        Assert.Contains(recorder.Messages, m => m is StartScanMessage { Mode: ScanMode.Quick });

        Assert.False(welcome.ShouldShow);
        await welcome.ShowIfNeededAsync();
        Assert.Single(dialogs.Dialogs);
    }

    [Fact]
    public async Task Skipping_changes_nothing_but_is_remembered()
    {
        using var tmp = new TempDir();
        var settings = new MemorySettings(tmp.Path);
        var autoStart = new FakeAutoStart();
        var dialogs = new FakeDialogs { OnDialog = d => ((WelcomeTourViewModel)d).SkipCommand.Execute(null), Answer = false };
        var welcome = new WelcomeTour(settings, autoStart, dialogs, new WeakReferenceMessenger(), NullLogService.Instance);

        await welcome.ShowAsync();

        Assert.False(welcome.ShouldShow);
        Assert.False(autoStart.IsEnabled);
        Assert.True(settings.Current.Updates.AutoCheck);
    }
}
