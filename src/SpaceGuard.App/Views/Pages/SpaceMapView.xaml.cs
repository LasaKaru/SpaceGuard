using System.Windows.Controls;
using System.Windows.Input;
using SpaceGuard.ViewModels.Pages;

namespace SpaceGuard.App.Views.Pages;

public partial class SpaceMapView : UserControl
{
    public SpaceMapView()
    {
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    // Backspace goes up a level, like Explorer.
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Back || e.OriginalSource is TextBox) return;
        if (DataContext is SpaceMapViewModel vm && vm.HasLocation)
        {
            vm.UpCommand.Execute(null);
            e.Handled = true;
        }
    }
}
