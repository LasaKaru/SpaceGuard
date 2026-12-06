using System.Windows;
using System.Windows.Controls;

namespace SpaceGuard.App.Controls;

/// <summary>Small attached properties consumed by control templates.</summary>
public static class Ui
{
    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.RegisterAttached(
        "Placeholder", typeof(string), typeof(Ui), new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.Inherits));

    public static string GetPlaceholder(DependencyObject d) => (string)d.GetValue(PlaceholderProperty);
    public static void SetPlaceholder(DependencyObject d, string value) => d.SetValue(PlaceholderProperty, value);

    /// <summary>Icon key (see IconConverter) shown inside buttons and text boxes.</summary>
    public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached(
        "Icon", typeof(string), typeof(Ui), new PropertyMetadata(null));

    public static string? GetIcon(DependencyObject d) => (string?)d.GetValue(IconProperty);
    public static void SetIcon(DependencyObject d, string? value) => d.SetValue(IconProperty, value);

    /// <summary>Marks the page's search box so Ctrl+F can focus it.</summary>
    public static readonly DependencyProperty IsSearchBoxProperty = DependencyProperty.RegisterAttached(
        "IsSearchBox", typeof(bool), typeof(Ui), new PropertyMetadata(false));

    public static bool GetIsSearchBox(DependencyObject d) => (bool)d.GetValue(IsSearchBoxProperty);
    public static void SetIsSearchBox(DependencyObject d, bool value) => d.SetValue(IsSearchBoxProperty, value);

    /// <summary>
    /// Re-selects the first item whenever a ComboBox ends up with no selection. Needed for option lists
    /// whose "All" entry has a null value: WPF treats SelectedValue = null as "select nothing".
    /// </summary>
    public static readonly DependencyProperty DefaultToFirstProperty = DependencyProperty.RegisterAttached(
        "DefaultToFirst", typeof(bool), typeof(Ui), new PropertyMetadata(false, OnDefaultToFirstChanged));

    public static bool GetDefaultToFirst(DependencyObject d) => (bool)d.GetValue(DefaultToFirstProperty);
    public static void SetDefaultToFirst(DependencyObject d, bool value) => d.SetValue(DefaultToFirstProperty, value);

    private static void OnDefaultToFirstChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ComboBox combo) return;
        combo.Loaded -= EnsureSelection;
        combo.SelectionChanged -= EnsureSelection;
        if (e.NewValue is true)
        {
            combo.Loaded += EnsureSelection;
            combo.SelectionChanged += EnsureSelection;
        }
    }

    private static void EnsureSelection(object sender, RoutedEventArgs e)
    {
        var combo = (ComboBox)sender;
        if (combo.SelectedIndex < 0 && combo.Items.Count > 0) combo.SelectedIndex = 0;
    }
}
