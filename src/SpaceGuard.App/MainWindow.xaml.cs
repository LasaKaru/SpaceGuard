using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SpaceGuard.App.Controls;
using SpaceGuard.App.Themes;
using SpaceGuard.ViewModels;
using SpaceGuard.ViewModels.Infrastructure;

namespace SpaceGuard.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly ThemeService _theme;
    private IInputElement? _focusBeforeDialog;

    public MainWindow(MainViewModel vm, ThemeService theme)
    {
        InitializeComponent();
        _vm = vm;
        _theme = theme;
        DataContext = vm;

        SourceInitialized += (_, _) => _theme.ApplyTitleBar(this);
        _theme.ThemeChanged += (_, _) => _theme.ApplyTitleBar(this);
        StateChanged += (_, _) => UpdateMaximizedState();
        PreviewKeyDown += OnPreviewKeyDown;
        vm.Dialogs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.Dialogs.IsOpen)) OnDialogChanged(vm.Dialogs.IsOpen);
        };
        UpdateMaximizedState();
    }

    // ------------------------------------------------------------------ caption buttons

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void UpdateMaximizedState()
    {
        var maximized = WindowState == WindowState.Maximized;
        // A maximized chromeless window overhangs the screen by the resize border; pad it back in.
        const double paddedBorder = 4;
        var b = SystemParameters.WindowResizeBorderThickness;
        RootGrid.Margin = maximized
            ? new Thickness(b.Left + paddedBorder, b.Top + paddedBorder, b.Right + paddedBorder, b.Bottom + paddedBorder)
            : new Thickness(0);
        MaximizeButton.Content = maximized ? "" : "";
        System.Windows.Automation.AutomationProperties.SetName(MaximizeButton, maximized ? "Restore" : "Maximize");
    }

    // ------------------------------------------------------------------ dialogs

    private void OnOverlayClicked(object sender, MouseButtonEventArgs e) => _vm.CloseDialogCommand.Execute(null);

    private void OnDialogChanged(bool isOpen)
    {
        if (isOpen)
        {
            _focusBeforeDialog ??= Keyboard.FocusedElement;
            if (DialogCard.RenderTransform is ScaleTransform scale && AnimationSettings.IsEnabled)
            {
                var d = AnimationSettings.Duration(220);
                var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1, d) { EasingFunction = ease });
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1, d) { EasingFunction = ease });
            }
            // Move focus into the dialog once its template is realised, unless the dialog
            // already focused something itself (e.g. the tour focuses its main button).
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (!DialogContent.IsKeyboardFocusWithin)
                    DialogContent.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }));
        }
        else
        {
            var previous = _focusBeforeDialog;
            _focusBeforeDialog = null;
            if (previous is UIElement { IsVisible: true } element) element.Focus();
        }
    }

    // ------------------------------------------------------------------ keyboard shortcuts

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);

        if (key == Key.Escape && _vm.Dialogs.IsOpen)
        {
            _vm.CloseDialogCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (_vm.Dialogs.IsOpen) return; // the dialog is modal

        if (ctrl && key >= Key.D1 && key <= Key.D9)
        {
            _vm.NavigateCommand.Execute((PageKey)(key - Key.D1));
            e.Handled = true;
        }
        else if (ctrl && key >= Key.NumPad1 && key <= Key.NumPad9)
        {
            _vm.NavigateCommand.Execute((PageKey)(key - Key.NumPad1));
            e.Handled = true;
        }
        else if (key == Key.F5)
        {
            _vm.RefreshCurrentCommand.Execute(null);
            e.Handled = true;
        }
        else if (ctrl && key == Key.F)
        {
            if (FindSearchBox(this) is { } box)
            {
                box.Focus();
                box.SelectAll();
            }
            e.Handled = true;
        }
    }

    private static TextBox? FindSearchBox(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBox box && Ui.GetIsSearchBox(box) && box.IsVisible && box.IsEnabled) return box;
            if (child is UIElement { IsVisible: false }) continue;
            var found = FindSearchBox(child);
            if (found is not null) return found;
        }
        return null;
    }
}
