using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using SpaceGuard.App.Themes;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.App.Controls;

public enum NumberDisplay
{
    Bytes,
    Integer,
    Percent,
}

/// <summary>A TextBlock whose number counts smoothly to each new value (sizes freed, files found…).</summary>
public sealed class AnimatedNumberText : TextBlock
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(AnimatedNumberText), new PropertyMetadata(0d, OnValueChanged));

    public static readonly DependencyProperty DisplayValueProperty = DependencyProperty.Register(
        nameof(DisplayValue), typeof(double), typeof(AnimatedNumberText), new PropertyMetadata(0d, OnDisplayChanged));

    public static readonly DependencyProperty DisplayProperty = DependencyProperty.Register(
        nameof(Display), typeof(NumberDisplay), typeof(AnimatedNumberText), new PropertyMetadata(NumberDisplay.Bytes, OnDisplayChanged));

    public static readonly DependencyProperty DurationMsProperty = DependencyProperty.Register(
        nameof(DurationMs), typeof(double), typeof(AnimatedNumberText), new PropertyMetadata(650d));

    public static readonly DependencyProperty PrefixProperty = DependencyProperty.Register(
        nameof(Prefix), typeof(string), typeof(AnimatedNumberText), new PropertyMetadata(string.Empty, OnDisplayChanged));

    public static readonly DependencyProperty SuffixProperty = DependencyProperty.Register(
        nameof(Suffix), typeof(string), typeof(AnimatedNumberText), new PropertyMetadata(string.Empty, OnDisplayChanged));

    public AnimatedNumberText() => UpdateText();

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double DisplayValue { get => (double)GetValue(DisplayValueProperty); set => SetValue(DisplayValueProperty, value); }
    public NumberDisplay Display { get => (NumberDisplay)GetValue(DisplayProperty); set => SetValue(DisplayProperty, value); }
    public double DurationMs { get => (double)GetValue(DurationMsProperty); set => SetValue(DurationMsProperty, value); }
    public string Prefix { get => (string)GetValue(PrefixProperty); set => SetValue(PrefixProperty, value); }
    public string Suffix { get => (string)GetValue(SuffixProperty); set => SetValue(SuffixProperty, value); }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var t = (AnimatedNumberText)d;
        var target = (double)e.NewValue;
        var duration = AnimationSettings.Duration(t.DurationMs);
        if (duration == TimeSpan.Zero)
        {
            t.BeginAnimation(DisplayValueProperty, null);
            t.DisplayValue = target;
            return;
        }
        t.BeginAnimation(DisplayValueProperty, new DoubleAnimation(target, duration) { EasingFunction = AnimationSettings.EaseOut });
    }

    private static void OnDisplayChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((AnimatedNumberText)d).UpdateText();

    private void UpdateText()
    {
        var v = DisplayValue;
        var text = Display switch
        {
            NumberDisplay.Integer => Math.Round(v).ToString("N0", CultureInfo.CurrentCulture),
            NumberDisplay.Percent => v.ToString("0", CultureInfo.CurrentCulture) + "%",
            _ => ByteSize.Format(v),
        };
        Text = Prefix + text + Suffix;
    }
}
