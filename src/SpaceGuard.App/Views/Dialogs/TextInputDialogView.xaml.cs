using System.Windows.Controls;

namespace SpaceGuard.App.Views.Dialogs;

public partial class TextInputDialogView : UserControl
{
    public TextInputDialogView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Input.Focus();
            Input.SelectAll();
        };
    }
}
