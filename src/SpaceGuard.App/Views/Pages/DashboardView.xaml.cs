using System.Windows.Controls;
using System.Windows.Input;
using SpaceGuard.ViewModels.Infrastructure;
using SpaceGuard.ViewModels.Pages;

namespace SpaceGuard.App.Views.Pages;

public partial class DashboardView : UserControl
{
    public DashboardView() => InitializeComponent();

    private void OnReclaimableClicked(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is DashboardViewModel vm) vm.NavigateCommand.Execute(PageKey.SmartClean);
    }

    private void OnProtectionClicked(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is DashboardViewModel vm) vm.NavigateCommand.Execute(PageKey.Safety);
    }
}
