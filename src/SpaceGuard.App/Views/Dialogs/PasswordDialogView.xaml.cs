using System.Windows;
using System.Windows.Controls;
using SpaceGuard.ViewModels.Dialogs;

namespace SpaceGuard.App.Views.Dialogs;

/// <summary>PasswordBox.Password is deliberately not bindable, so it's pushed to the VM here.</summary>
public partial class PasswordDialogView : UserControl
{
    public PasswordDialogView()
    {
        InitializeComponent();
        Loaded += (_, _) => PasswordInput.Focus();
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is PasswordDialogViewModel vm) vm.Password = PasswordInput.Password;
    }

    private void OnConfirmChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is PasswordDialogViewModel vm) vm.ConfirmPassword = ConfirmInput.Password;
    }
}
