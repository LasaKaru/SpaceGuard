using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using SpaceGuard.App.Themes;

namespace SpaceGuard.App.Controls;

/// <summary>Circular progress / storage ring with eased value changes and an indeterminate spin mode.</summary>
public sealed class ProgressRing : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(ProgressRing), new PropertyMetadata(0d, OnValueChanged));

    public static readonly DependencyProperty DisplayValueProperty = DependencyProperty.Register(
        nameof(DisplayValue), typeof(double), typeof(ProgressRing), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(
        nameof(Thickness), typeof(double), typeof(ProgressRing), new FrameworkPropertyMetadata(10d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(ProgressRing), new FrameworkPropertyMetadata(Brushes.LightGray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IndicatorBrushProperty = DependencyProperty.Register(
        nameof(IndicatorBrush), typeof(Brush), typeof(ProgressRing), new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsIndeterminateProperty = DependencyProperty.Register(
        nameof(IsIndeterminate), typeof(bool), typeof(ProgressRing), new PropertyMetadata(false, OnIndeterminateChanged));

    public static readonly DependencyProperty RotationProperty = DependencyProperty.Register(
        nameof(Rotation), typeof(double), typeof(ProgressRing), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public ProgressRing()
    {
        Loaded += (_, _) => UpdateSpin();
        Unloaded += (_, _) => BeginAnimation(RotationProperty, null);
    }

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double DisplayValue { get => (double)GetValue(DisplayValueProperty); set => SetValue(DisplayValueProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }
    public Brush TrackBrush { get => (Brush)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public Brush IndicatorBrush { get => (Brush)GetValue(IndicatorBrushProperty); set => SetValue(IndicatorBrushProperty, value); }
    public bool IsIndeterminate { get => (bool)GetValue(IsIndeterminateProperty); set => SetValue(IsIndeterminateProperty, value); }
    public double Rotation { get => (double)GetValue(RotationProperty); set => SetValue(RotationProperty, value); }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ring = (ProgressRing)d;
        var target = Math.Clamp((double)e.NewValue, 0, 100);
        var duration = AnimationSettings.Duration(700);
        if (duration == TimeSpan.Zero || !ring.IsLoaded)
        {
            ring.BeginAnimation(DisplayValueProperty, null);
            ring.DisplayValue = target;
            return;
        }
        ring.BeginAnimation(DisplayValueProperty, new DoubleAnimation(target, duration) { EasingFunction = AnimationSettings.EaseOut });
    }

    private static void OnIndeterminateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((ProgressRing)d).UpdateSpin();

    private void UpdateSpin()
    {
        if (IsIndeterminate && IsLoaded)
        {
            var seconds = AnimationSettings.IsEnabled ? 1.1 : 4;
            BeginAnimation(RotationProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever });
        }
        else
        {
            BeginAnimation(RotationProperty, null);
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= Thickness) return;
        var radius = (size - Thickness) / 2;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);

        dc.DrawEllipse(null, new Pen(TrackBrush, Thickness), center, radius, radius);

        double start, sweep;
        if (IsIndeterminate)
        {
            start = Rotation - 90;
            sweep = 100;
        }
        else
        {
            start = -90;
            sweep = 360 * Math.Clamp(DisplayValue, 0, 100) / 100;
        }

        if (sweep <= 0.2) return;
        var pen = new Pen(IndicatorBrush, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (sweep >= 359.9)
        {
            dc.DrawEllipse(null, pen, center, radius, radius);
            return;
        }

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(PointOnCircle(center, radius, start), false, false);
            ctx.ArcTo(PointOnCircle(center, radius, start + sweep), new Size(radius, radius), 0, sweep > 180, SweepDirection.Clockwise, true, false);
        }
        geometry.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }

    private static Point PointOnCircle(Point center, double radius, double angleDegrees)
    {
        var rad = angleDegrees * Math.PI / 180;
        return new Point(center.X + radius * Math.Cos(rad), center.Y + radius * Math.Sin(rad));
    }
}
