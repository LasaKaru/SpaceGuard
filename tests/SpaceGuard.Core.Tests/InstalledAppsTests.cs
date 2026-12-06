using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Apps;
using SpaceGuard.ViewModels.Pages;
using Xunit;

namespace SpaceGuard.Core.Tests;

public class InstalledAppsTests
{
    private static Func<string, object?> Values(params (string Key, object Value)[] values)
    {
        var map = values.ToDictionary(v => v.Key, v => v.Value);
        return k => map.TryGetValue(k, out var v) ? v : null;
    }

    [Fact]
    public void FromValues_ReadsTypicalEntry()
    {
        var app = InstalledAppsService.FromValues("id", Values(
            ("DisplayName", " Contoso Editor "),
            ("Publisher", "Contoso"),
            ("DisplayVersion", "2.4.1"),
            ("EstimatedSize", 2048),
            ("InstallDate", "20240315"),
            ("InstallLocation", "\"C:\\Program Files\\Contoso\""),
            ("UninstallString", "\"C:\\Program Files\\Contoso\\uninstall.exe\" /S"),
            ("DisplayIcon", "\"C:\\Program Files\\Contoso\\editor.exe\",0")), AppScope.Machine, false);

        Assert.NotNull(app);
        Assert.Equal("Contoso Editor", app!.Name);
        Assert.Equal(2048 * 1024L, app.ReportedBytes);
        Assert.Equal(new DateTime(2024, 3, 15), app.InstallDate);
        Assert.Equal(@"C:\Program Files\Contoso", app.InstallLocation);
        Assert.Equal(@"C:\Program Files\Contoso\editor.exe", app.IconPath);
        Assert.True(app.CanUninstall);
    }

    [Theory]
    [InlineData("SystemComponent", 1)]
    [InlineData("ParentKeyName", "OfficeParent")]
    [InlineData("ReleaseType", "Security Update")]
    public void FromValues_HidesComponentsAndUpdates(string key, object value)
    {
        var app = InstalledAppsService.FromValues("id", Values(("DisplayName", "Thing"), (key, value)), AppScope.Machine, false);
        Assert.Null(app);
    }

    [Fact]
    public void FromValues_HidesNamelessAndKbEntries()
    {
        Assert.Null(InstalledAppsService.FromValues("id", Values(("Publisher", "X")), AppScope.User, false));
        Assert.Null(InstalledAppsService.FromValues("id", Values(("DisplayName", "KB5034441")), AppScope.User, false));
    }

    [Fact]
    public void FromValues_NoRemoveDisablesUninstall()
    {
        var app = InstalledAppsService.FromValues("id", Values(("DisplayName", "Runtime"), ("UninstallString", "x.exe"), ("NoRemove", 1)), AppScope.Machine, false);
        Assert.False(app!.CanUninstall);
    }

    [Theory]
    [InlineData("20231201", 2023, 12, 1)]
    [InlineData("2023-12-01", 2023, 12, 1)]
    public void ParseInstallDate_HandlesFormats(string input, int y, int m, int d) =>
        Assert.Equal(new DateTime(y, m, d), InstalledAppsService.ParseInstallDate(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage")]
    public void ParseInstallDate_InvalidIsNull(string? input) => Assert.Null(InstalledAppsService.ParseInstallDate(input));

    [Theory]
    [InlineData("MsiExec.exe /I{1234-ABCD}", "MsiExec.exe /X{1234-ABCD}")]
    [InlineData("MsiExec.exe /X{1234-ABCD}", "MsiExec.exe /X{1234-ABCD}")]
    [InlineData("\"C:\\a\\uninst.exe\" /I{x}", "\"C:\\a\\uninst.exe\" /I{x}")]
    public void NormalizeMsiCommand_SwitchesInstallToUninstall(string input, string expected) =>
        Assert.Equal(expected, InstalledAppsService.NormalizeMsiCommand(input));

    [Theory]
    [InlineData("\"C:\\Program Files\\App\\unins000.exe\" /SILENT", "C:\\Program Files\\App\\unins000.exe", "/SILENT")]
    [InlineData("C:\\Program Files\\App\\uninstall.exe --remove", "C:\\Program Files\\App\\uninstall.exe", "--remove")]
    [InlineData("MsiExec.exe /X{GUID}", "MsiExec.exe", "/X{GUID}")]
    [InlineData("rundll32 shell32.dll,Foo", "rundll32", "shell32.dll,Foo")]
    public void SplitCommand_SeparatesExecutable(string command, string file, string args)
    {
        var (f, a) = InstalledAppsService.SplitCommand(command);
        Assert.Equal(file, f);
        Assert.Equal(args, a);
    }

    [Fact]
    public void Deduplicate_KeepsMostCompleteEntry()
    {
        var a = new InstalledApp { Id = "64", Name = "Tool", Version = "1.0", ReportedBytes = 0, UninstallCommand = null };
        var b = new InstalledApp { Id = "32", Name = "tool", Version = "1.0", ReportedBytes = 500, UninstallCommand = "u.exe", Is32Bit = true };
        var c = new InstalledApp { Id = "other", Name = "Tool", Version = "2.0" };

        var result = InstalledAppsService.Deduplicate(new[] { a, b, c });

        Assert.Equal(2, result.Count);
        Assert.Contains(result, x => x.Id == "32");
        Assert.Contains(result, x => x.Id == "other");
    }

    [Fact]
    public void Filter_SearchesNameAndPublisherAndSorts()
    {
        var apps = new[]
        {
            new InstalledAppViewModel(new InstalledApp { Id = "1", Name = "Alpha", Publisher = "Zed Corp", ReportedBytes = 10, InstallDate = new DateTime(2020, 1, 1) }),
            new InstalledAppViewModel(new InstalledApp { Id = "2", Name = "Bravo", Publisher = "Acme", ReportedBytes = 300, InstallDate = new DateTime(2024, 1, 1) }),
            new InstalledAppViewModel(new InstalledApp { Id = "3", Name = "Charlie", Publisher = "Acme", ReportedBytes = 20 }),
        };

        Assert.Equal(new[] { "Bravo", "Charlie", "Alpha" }, AppsViewModel.Filter(apps, null, AppSort.Size).Select(a => a.Name));
        Assert.Equal(new[] { "Bravo", "Alpha", "Charlie" }, AppsViewModel.Filter(apps, "", AppSort.InstallDate).Select(a => a.Name));
        Assert.Equal(new[] { "Bravo", "Charlie" }, AppsViewModel.Filter(apps, "acme", AppSort.Name).Select(a => a.Name));
        Assert.Equal(new[] { "Alpha" }, AppsViewModel.Filter(apps, "alp", AppSort.Name).Select(a => a.Name));
    }
}
