using System.Windows.Controls;

namespace SpaceGuard.App.Views.Dialogs;

public partial class WelcomeTourView : UserControl
{
    public WelcomeTourView()
    {
        InitializeComponent();
        // Start on "Show me around" so Enter walks the tour instead of hitting "Skip tour".
        Loaded += (_, _) => NextButton.Focus();
    }
}
