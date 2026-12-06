using SpaceGuard.Core.Models;
using SpaceGuard.ViewModels.Items;

namespace SpaceGuard.Core.Tests;

public class ViewModelTests
{
    private sealed class Host : ISelectionHost
    {
        public int Calls;
        public void RecalculateSelection() => Calls++;
    }

    private static CategoryResultViewModel Category(Host host, bool preselect, params long[] sizes)
    {
        var info = new CategoryInfo { Id = "t", Name = "Temp", Description = "d" };
        var result = new CategoryScanResult { Category = info };
        foreach (var s in sizes) result.Items.Add(new ScanItem { Path = $@"C:\t\{s}.tmp", CategoryId = "t", Size = s });
        result.Items.Add(new ScanItem { Path = @"C:\t\info", CategoryId = "t", Size = 1000, Action = ItemActionKind.InfoOnly });
        return new CategoryResultViewModel(result, host, preselect, isElevated: true);
    }

    [Fact]
    public void Selection_totals_and_tristate()
    {
        var host = new Host();
        var c = Category(host, preselect: true, 100, 200, 300);

        Assert.Equal(true, c.IsChecked);
        Assert.Equal(600, c.SelectedBytes);
        Assert.Equal(3, c.SelectedCount);
        Assert.Equal(600, c.TotalBytes); // info-only items never count

        c.AllItems.First(i => i.Size == 200).IsChecked = false;
        Assert.Null(c.IsChecked);
        Assert.Equal(400, c.SelectedBytes);

        c.IsChecked = false;
        Assert.Equal(false, c.IsChecked);
        Assert.Equal(0, c.SelectedBytes);

        c.IsChecked = true;
        Assert.Equal(600, c.SelectedBytes);
        Assert.True(host.Calls >= 3);
    }

    [Fact]
    public void Info_items_can_never_be_selected()
    {
        var c = Category(new Host(), preselect: true, 1);
        var info = c.AllItems.Single(i => !i.IsSelectable);
        info.IsChecked = true;
        Assert.False(info.IsChecked);
    }

    [Fact]
    public void Filter_and_remove()
    {
        var c = Category(new Host(), preselect: true, 100, 200, 300);
        c.ApplyFilter("200");
        Assert.Single(c.VisibleItems);
        Assert.True(c.IsExpanded);

        var remove = c.AllItems.Where(i => i.Size >= 200 && i.IsSelectable).ToHashSet();
        c.RemoveItems(remove, null);
        Assert.Equal(2, c.ItemCount);
        Assert.Equal(100, c.SelectedBytes);
    }
}
