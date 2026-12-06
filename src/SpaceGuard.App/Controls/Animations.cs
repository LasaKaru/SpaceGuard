using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using SpaceGuard.App.Themes;

namespace SpaceGuard.App.Controls;

/// <summary>Attached animation behaviours used throughout the views.</summary>
public static class Animations
{
    // ---------------------------------------------------------------- FadeIn (staggered)

    public static readonly DependencyProperty FadeInProperty = DependencyProperty.RegisterAttached(
        "FadeIn", typeof(bool), typeof(Animations), new PropertyMetadata(false, OnFadeInChanged));

    public static bool GetFadeIn(DependencyObject d) => (bool)d.GetValue(FadeInProperty);
    public static void SetFadeIn(DependencyObject d, bool value) => d.SetValue(FadeInProperty, value);

    private static void OnFadeInChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        fe.Loaded -= OnFadeInLoaded;
        if (e.NewValue is true) fe.Loaded += OnFadeInLoaded;
    }

    private static void OnFadeInLoaded(object sender, RoutedEventArgs e)
    {
        var fe = (FrameworkElement)sender;
        var duration = AnimationSettings.Duration(380);
        if (duration == TimeSpan.Zero) return;

        var index = FindItemIndex(fe);
        var delay = AnimationSettings.IsFull ? TimeSpan.FromMilliseconds(Math.Min(index, 12) * 45) : TimeSpan.Zero;

        if (fe.RenderTransform is not TranslateTransform translate || translate.IsFrozen)
        {
            translate = new TranslateTransform();
            fe.RenderTransform = translate;
        }

        fe.Opacity = 0;
        fe.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, duration) { BeginTime = delay, EasingFunction = AnimationSettings.EaseOut });
        translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, duration) { BeginTime = delay, EasingFunction = AnimationSettings.EaseOut });
    }

    private static int FindItemIndex(DependencyObject element)
    {
        DependencyObject? current = element;
        for (var depth = 0; current is not null && depth < 8; depth++)
        {
            var owner = ItemsControl.ItemsControlFromItemContainer(current);
            if (owner is not null) return Math.Max(0, owner.ItemContainerGenerator.IndexFromContainer(current));
            current = VisualTreeHelper.GetParent(current);
        }
        return 0;
    }

    // ---------------------------------------------------------------- Expand / collapse (height animation)

    public static readonly DependencyProperty IsExpandedProperty = DependencyProperty.RegisterAttached(
        "IsExpanded", typeof(bool), typeof(Animations), new PropertyMetadata(false, OnIsExpandedChanged));

    public static bool GetIsExpanded(DependencyObject d) => (bool)d.GetValue(IsExpandedProperty);
    public static void SetIsExpanded(DependencyObject d, bool value) => d.SetValue(IsExpandedProperty, value);

    private static void OnIsExpandedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        var expand = (bool)e.NewValue;

        if (fe.LayoutTransform is not ScaleTransform scale || scale.IsFrozen)
        {
            scale = new ScaleTransform(1, expand ? 0 : 1);
            fe.LayoutTransform = scale;
        }

        var duration = fe.IsLoaded ? AnimationSettings.Duration(260) : TimeSpan.Zero;
        if (duration == TimeSpan.Zero)
        {
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            fe.BeginAnimation(UIElement.OpacityProperty, null);
            scale.ScaleY = expand ? 1 : 0;
            fe.Opacity = expand ? 1 : 0;
            fe.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        if (expand) fe.Visibility = Visibility.Visible;
        var anim = new DoubleAnimation(expand ? 1 : 0, duration) { EasingFunction = AnimationSettings.EaseInOut };
        if (!expand)
        {
            anim.Completed += (_, _) =>
            {
                if (!GetIsExpanded(fe)) fe.Visibility = Visibility.Collapsed;
            };
        }
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
        fe.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(expand ? 1 : 0, duration));
    }

    // ---------------------------------------------------------------- Fade out (item removal)

    public static readonly DependencyProperty IsRemovingProperty = DependencyProperty.RegisterAttached(
        "IsRemoving", typeof(bool), typeof(Animations), new PropertyMetadata(false, OnIsRemovingChanged));

    public static bool GetIsRemoving(DependencyObject d) => (bool)d.GetValue(IsRemovingProperty);
    public static void SetIsRemoving(DependencyObject d, bool value) => d.SetValue(IsRemovingProperty, value);

    private static void OnIsRemovingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        if (e.NewValue is not true)
        {
            fe.BeginAnimation(UIElement.OpacityProperty, null);
            fe.Opacity = 1;
            return;
        }

        var duration = AnimationSettings.Duration(360);
        if (duration == TimeSpan.Zero) return;
        if (fe.RenderTransform is not TranslateTransform translate || translate.IsFrozen)
        {
            translate = new TranslateTransform();
            fe.RenderTransform = translate;
        }
        fe.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, duration) { EasingFunction = AnimationSettings.EaseInOut });
        translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(40, duration) { EasingFunction = AnimationSettings.EaseInOut });
    }

    // ---------------------------------------------------------------- Pulse (glow on the clean button)

    public static readonly DependencyProperty PulseProperty = DependencyProperty.RegisterAttached(
        "Pulse", typeof(bool), typeof(Animations), new PropertyMetadata(false, OnPulseChanged));

    public static bool GetPulse(DependencyObject d) => (bool)d.GetValue(PulseProperty);
    public static void SetPulse(DependencyObject d, bool value) => d.SetValue(PulseProperty, value);

    private static void OnPulseChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element) return;
        if (e.NewValue is true && AnimationSettings.IsFull)
        {
            element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.35, 0.85, TimeSpan.FromSeconds(1.4))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = AnimationSettings.EaseInOut,
            });
        }
        else
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = e.NewValue is true ? 0.6 : 0;
        }
    }

    // ---------------------------------------------------------------- Float (empty-state illustrations)

    public static readonly DependencyProperty FloatProperty = DependencyProperty.RegisterAttached(
        "Float", typeof(bool), typeof(Animations), new PropertyMetadata(false, OnFloatChanged));

    public static bool GetFloat(DependencyObject d) => (bool)d.GetValue(FloatProperty);
    public static void SetFloat(DependencyObject d, bool value) => d.SetValue(FloatProperty, value);

    private static void OnFloatChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        fe.Loaded -= OnFloatLoaded;
        fe.Unloaded -= OnFloatUnloaded;
        if (e.NewValue is true)
        {
            fe.Loaded += OnFloatLoaded;
            fe.Unloaded += OnFloatUnloaded;
            if (fe.IsLoaded) OnFloatLoaded(fe, new RoutedEventArgs());
        }
    }

    /// <summary>A slow up-and-down bob with a soft breathing scale, only at the Full animation level.</summary>
    private static void OnFloatLoaded(object sender, RoutedEventArgs e)
    {
        var fe = (FrameworkElement)sender;
        if (!AnimationSettings.IsFull) return;
        var translate = new TranslateTransform();
        var scale = new ScaleTransform(1, 1);
        fe.RenderTransformOrigin = new Point(0.5, 0.5);
        fe.RenderTransform = new TransformGroup { Children = { scale, translate } };
        var bob = new DoubleAnimation(-5, 5, TimeSpan.FromSeconds(2.6)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = AnimationSettings.EaseInOut };
        var breathe = new DoubleAnimation(0.97, 1.03, TimeSpan.FromSeconds(2.6)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = AnimationSettings.EaseInOut };
        translate.BeginAnimation(TranslateTransform.YProperty, bob);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, breathe);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, breathe);
    }

    private static void OnFloatUnloaded(object sender, RoutedEventArgs e)
    {
        var fe = (FrameworkElement)sender;
        fe.RenderTransform = Transform.Identity;
    }
}
