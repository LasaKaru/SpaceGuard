using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.RegistryCleaning;
using SpaceGuard.ViewModels.Pages;

namespace SpaceGuard.Core.Tests;

public class RegistryViewModelTests
{
    private static (RegistryViewModel Vm, FakeRegistry Reg, FakeDialogs Dialogs, MemorySettings Settings) Create(TempDir tmp, bool elevated)
    {
        var (reg, probe) = RegistryCleanerTests.Sample();
        var settings = new MemorySettings(tmp.Path);
        var service = RegistryCleanerTests.Service(reg, probe, settings);
        var dialogs = new FakeDialogs();
        var vm = new RegistryViewModel(service, settings, new FakeActions(), dialogs, new AllowGuard(), new FakeToasts(),
            new FakeShell { IsElevated = elevated }, NullLogService.Instance);
        return (vm, reg, dialogs, settings);
    }

    [Fact]
    public async Task Scan_groups_issues_and_leaves_admin_entries_unselected_when_not_elevated()
    {
        using var tmp = new TempDir();
        var (vm, _, _, _) = Create(tmp, elevated: false);
        Assert.True(vm.ShowIntro);

        await vm.ScanCommand.ExecuteAsync(null);

        Assert.False(vm.ShowIntro);
        Assert.Equal(6, vm.IssueCount);
        Assert.Equal(6, vm.Groups.Count);
        // Only the two HKCU entries (startup + MUI cache) start selected.
        Assert.Equal(2, vm.SelectedCount);
        Assert.Equal(4, vm.AdminOnlyCount);

        var group = vm.Groups.First(g => g.Kind == RegistryIssueKind.ObsoleteSoftware);
        Assert.Equal(false, group.IsSelected);
        group.IsSelected = true;
        Assert.Equal(3, vm.SelectedCount);
    }

    [Fact]
    public async Task Fix_confirms_backs_up_and_removes_fixed_rows()
    {
        using var tmp = new TempDir();
        var (vm, reg, dialogs, _) = Create(tmp, elevated: true);
        await vm.ScanCommand.ExecuteAsync(null);
        Assert.Equal(6, vm.SelectedCount);

        await vm.FixSelectedCommand.ExecuteAsync(null);

        var request = Assert.Single(dialogs.Confirmations);
        Assert.Equal(6, request.TotalItems);
        Assert.Contains(request.Warnings, w => w.Contains("backup"));
        Assert.Equal(0, vm.IssueCount);
        Assert.Empty(vm.Groups);
        Assert.True(vm.HasBackups);
        Assert.False(reg.KeyExists(RegHive.LocalMachine, RegistryScanner.Uninstall + @"\Gone"));
        Assert.True(vm.ShowEmpty);
    }

    [Fact]
    public async Task Cancelled_confirmation_changes_nothing()
    {
        using var tmp = new TempDir();
        var (vm, reg, dialogs, _) = Create(tmp, elevated: true);
        dialogs.Answer = false;
        await vm.ScanCommand.ExecuteAsync(null);
        await vm.FixSelectedCommand.ExecuteAsync(null);

        Assert.Equal(6, vm.IssueCount);
        Assert.False(vm.HasBackups);
        Assert.True(reg.KeyExists(RegHive.LocalMachine, RegistryScanner.Uninstall + @"\Gone"));
    }

    [Fact]
    public async Task Ignore_hides_the_entry_and_remembers_it()
    {
        using var tmp = new TempDir();
        var (vm, _, _, settings) = Create(tmp, elevated: true);
        await vm.ScanCommand.ExecuteAsync(null);
        var item = vm.Groups.SelectMany(g => g.Items).First();

        vm.IgnoreCommand.Execute(item);

        Assert.Equal(5, vm.IssueCount);
        Assert.Contains(item.Model.Id, settings.Current.RegistryIgnore);
        Assert.Equal(1, vm.IgnoredCount);
        await vm.ScanCommand.ExecuteAsync(null);
        Assert.Equal(5, vm.IssueCount);
    }

    [Fact]
    public void Summaries_read_naturally()
    {
        Assert.Equal("3 entries removed. Backup saved.", RegistryViewModel.Summarize(new RegistryFixResult(3, 0, 0, "b.reg", false, Array.Empty<string>())));
        Assert.Equal("1 entry removed, 2 couldn't be changed. Backup saved.", RegistryViewModel.Summarize(new RegistryFixResult(1, 0, 2, "b.reg", false, Array.Empty<string>())));
        Assert.StartsWith("Dry run: 4 entries", RegistryViewModel.Summarize(new RegistryFixResult(4, 0, 0, "b.reg", true, Array.Empty<string>())));
    }
}
