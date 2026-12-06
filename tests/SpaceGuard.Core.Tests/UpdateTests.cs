using System.Net;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Updates;
using SpaceGuard.ViewModels.Abstractions;
using SpaceGuard.ViewModels.Infrastructure;

namespace SpaceGuard.Core.Tests;

public class UpdateTests
{
    private sealed class FakeHandler : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Body { get; set; } = "{}";
        public Exception? Throw { get; set; }
        public List<HttpRequestMessage> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            if (Throw is not null) throw Throw;
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Body) });
        }
    }

    private sealed class FakeNotifications : INotificationService
    {
        public List<(string Title, NotificationButton? Button)> Sent { get; } = new();
        public void Notify(string title, string message, NotificationKind kind = NotificationKind.Info, NotificationButton? button = null) => Sent.Add((title, button));
    }

    private const string Release = """
        {
          "tag_name": "v1.2.0",
          "name": "SpaceGuard 1.2",
          "body": "Registry cleaner, toasts and more.",
          "html_url": "https://github.com/LasaKaru/SpaceGuard/releases/tag/v1.2.0",
          "published_at": "2026-12-01T10:00:00Z",
          "draft": false,
          "prerelease": false,
          "assets": [
            { "name": "SpaceGuard-1.2.0-portable.zip", "browser_download_url": "https://github.com/x/portable.zip", "size": 100 },
            { "name": "SpaceGuard-1.2.0-x64-setup.exe", "browser_download_url": "https://github.com/x/setup.exe", "size": 2048 },
            { "name": "checksums.txt", "browser_download_url": "https://github.com/x/sums.txt", "size": 1 }
          ]
        }
        """;

    private static (UpdateService Service, FakeHandler Handler, MemorySettings Settings) Create(TempDir tmp, string current = "1.0.0", DateTime? now = null)
    {
        var handler = new FakeHandler();
        var settings = new MemorySettings(tmp.Path);
        var clock = now ?? new DateTime(2026, 12, 6, 12, 0, 0);
        return (new UpdateService(handler, settings, NullLogService.Instance, current, () => clock), handler, settings);
    }

    [Theory]
    [InlineData("1.2.0", "1.1.9", 1)]
    [InlineData("v1.2.0", "1.2.0", 0)]
    [InlineData("1.2", "1.2.0", 0)]
    [InlineData("1.10.0", "1.9.0", 1)]
    [InlineData("1.2.0-beta.1", "1.2.0", -1)]
    [InlineData("1.2.0-beta.2", "1.2.0-beta.10", -1)]
    [InlineData("1.2.0-rc.1", "1.2.0-beta.5", 1)]
    [InlineData("garbage", "1.0.0", -1)]
    public void Versions_compare_semantically(string a, string b, int expected) => Assert.Equal(expected, Math.Sign(SemVersion.Compare(a, b)));

    [Fact]
    public async Task Newer_release_is_reported_with_best_download()
    {
        using var tmp = new TempDir();
        var (service, handler, settings) = Create(tmp);
        handler.Body = Release;

        var result = await service.CheckAsync();

        Assert.Equal(UpdateStatus.UpdateAvailable, result.Status);
        Assert.Equal("1.2.0", result.Latest!.Version);
        Assert.Equal("SpaceGuard-1.2.0-x64-setup.exe", result.Latest.DownloadName);
        Assert.Equal(2048, result.Latest.DownloadBytes);
        Assert.StartsWith("https://github.com/LasaKaru/SpaceGuard/releases", result.Latest.PageUrl);
        Assert.Equal(new DateTime(2026, 12, 6, 12, 0, 0), settings.Current.Updates.LastCheck);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(Brand.LatestReleaseApi, request.RequestUri!.ToString());
        Assert.Contains("SpaceGuard", request.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task Same_version_is_up_to_date_and_404_means_no_releases()
    {
        using var tmp = new TempDir();
        var (service, handler, _) = Create(tmp, current: "1.2.0");
        handler.Body = Release;
        Assert.Equal(UpdateStatus.UpToDate, (await service.CheckAsync()).Status);

        handler.Status = HttpStatusCode.NotFound;
        Assert.Equal(UpdateStatus.NoReleases, (await service.CheckAsync()).Status);
    }

    [Fact]
    public async Task Failures_are_reported_not_thrown_and_do_not_count_as_a_check()
    {
        using var tmp = new TempDir();
        var (service, handler, settings) = Create(tmp);
        handler.Throw = new HttpRequestException("offline");
        var offline = await service.CheckAsync();
        Assert.Equal(UpdateStatus.Failed, offline.Status);
        Assert.Contains("internet", offline.Error);
        Assert.Null(settings.Current.Updates.LastCheck);

        handler.Throw = null;
        handler.Status = HttpStatusCode.Forbidden;
        Assert.Contains("limiting", (await service.CheckAsync()).Error);
    }

    [Fact]
    public void Release_workflow_assets_pick_the_app_zip_not_the_cli()
    {
        var r = UpdateService.Parse("""
            { "tag_name": "v1.1.0", "assets": [
              { "name": "spaceguard-cli-1.1.0-win-x64.zip", "browser_download_url": "https://github.com/x/cli.zip", "size": 5 },
              { "name": "SHA256SUMS.txt", "browser_download_url": "https://github.com/x/sums.txt", "size": 1 },
              { "name": "winget-manifests-1.1.0.zip", "browser_download_url": "https://github.com/x/winget.zip", "size": 2 },
              { "name": "SpaceGuard-1.1.0-win-x64.zip", "browser_download_url": "https://github.com/x/app.zip", "size": 9 } ] }
            """);
        Assert.Equal("SpaceGuard-1.1.0-win-x64.zip", r!.DownloadName);
    }

    [Fact]
    public void Drafts_prereleases_and_bad_links_are_handled()
    {
        Assert.Null(UpdateService.Parse("""{ "tag_name": "v2.0.0", "prerelease": true }"""));
        Assert.Null(UpdateService.Parse("""{ "tag_name": "v2.0.0", "draft": true }"""));
        Assert.Null(UpdateService.Parse("""{ "tag_name": "latest" }"""));
        var r = UpdateService.Parse("""{ "tag_name": "2.0.0", "html_url": "http://evil.example/", "assets": [ { "name": "a.exe", "browser_download_url": "http://evil.example/a.exe" } ] }""");
        Assert.Equal(Brand.ReleasesPage, r!.PageUrl);
        Assert.Null(r.DownloadUrl);
        Assert.Equal("SpaceGuard 2.0.0", r.Title);
    }

    [Fact]
    public void Auto_check_is_due_daily_and_skips_are_remembered()
    {
        using var tmp = new TempDir();
        var (service, _, settings) = Create(tmp);
        Assert.True(service.IsAutoCheckDue);
        settings.Current.Updates.LastCheck = new DateTime(2026, 12, 6, 1, 0, 0);
        Assert.False(service.IsAutoCheckDue);
        settings.Current.Updates.LastCheck = new DateTime(2026, 12, 5, 11, 0, 0);
        Assert.True(service.IsAutoCheckDue);
        settings.Current.Updates.AutoCheck = false;
        Assert.False(service.IsAutoCheckDue);

        service.Skip("1.2.0");
        Assert.True(service.IsSkipped("1.2.0"));
        Assert.True(service.IsSkipped("v1.1.0"));
        Assert.False(service.IsSkipped("1.3.0"));
    }

    [Fact]
    public async Task Background_check_notifies_once_per_version_and_respects_skip()
    {
        using var tmp = new TempDir();
        var (service, handler, _) = Create(tmp);
        handler.Body = Release;
        var notifications = new FakeNotifications();
        var toasts = new FakeToasts();
        var vm = new UpdatesViewModel(service, new MemorySettings(tmp.Path), notifications, new FakeActions(), toasts, NullLogService.Instance);

        await vm.CheckAsync(manual: false, CancellationToken.None);
        await vm.CheckAsync(manual: false, CancellationToken.None);

        var sent = Assert.Single(notifications.Sent);
        Assert.Contains("1.2.0", sent.Title);
        Assert.Equal(NotificationActions.Update, sent.Button!.Action);
        Assert.True(vm.IsUpdateAvailable);
        Assert.True(vm.ShowBadge);
        Assert.Equal("Download (2 KB)", vm.DownloadText);
        Assert.Empty(toasts.Shown);

        vm.SkipVersionCommand.Execute(null);
        Assert.False(vm.ShowBadge);
    }

    [Fact]
    public async Task Manual_check_reports_in_app()
    {
        using var tmp = new TempDir();
        var (service, handler, _) = Create(tmp, current: "1.2.0");
        handler.Body = Release;
        var toasts = new FakeToasts();
        var actions = new FakeActions();
        var vm = new UpdatesViewModel(service, new MemorySettings(tmp.Path), new FakeNotifications(), actions, toasts, NullLogService.Instance);

        await vm.CheckNowCommand.ExecuteAsync(null);

        Assert.Contains("up to date", vm.StatusText);
        Assert.Contains(toasts.Shown, t => t.Message.Contains("up to date"));
        vm.OpenReleasePageCommand.Execute(null);
        Assert.StartsWith("https://github.com/LasaKaru/SpaceGuard/releases", Assert.Single(actions.Opened));
    }
}
