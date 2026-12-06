using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using SpaceGuard.App.Themes;

namespace SpaceGuard.App.Controls;

/// <summary>
/// The HelaO2 "O" mark (ring + white badge with a pulse line), drawn as vectors so it is crisp at any
/// size and follows the theme. When animations are on, a heartbeat trace sweeps across the badge.
/// </summary>
public sealed class BrandMark : FrameworkElement
{
    // Pulse line in badge units (-1..1), traced from the logo: flat, small rise, tall drop, recovery, flat.
    private static readonly Point[] Pulse =
    {
        new(-0.62, 0.02), new(-0.24, 0.02), new(-0.12, -0.34), new(0.04, 0.42), new(0.17, -0.12), new(0.26, 0.02), new(0.62, 0.02),
    };

    private static readonly Brush BadgeFill = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF)));
    private static readonly Brush Ink = Freeze(new SolidColorBrush(Color.FromRgb(0x0A, 0x0F, 0x1A)));

    public static readonly DependencyProperty RingBrushProperty = DependencyProperty.Register(
        nameof(RingBrush), typeof(Brush), typeof(BrandMark), new FrameworkPropertyMetadata(Brushes.MidnightBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsAnimatedProperty = DependencyProperty.Register(
        nameof(IsAnimated), typeof(bool), typeof(BrandMark), new PropertyMetadata(true, (d, _) => ((BrandMark)d).UpdateAnimation()));

    private static readonly DependencyProperty PhaseProperty = DependencyProperty.Register(
        "Phase", typeof(double), typeof(BrandMark), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush RingBrush { get => (Brush)GetValue(RingBrushProperty); set => SetValue(RingBrushProperty, value); }
    public bool IsAnimated { get => (bool)GetValue(IsAnimatedProperty); set => SetValue(IsAnimatedProperty, value); }

    public BrandMark()
    {
        Loaded += (_, _) => UpdateAnimation();
        Unloaded += (_, _) => BeginAnimation(PhaseProperty, null);
    }

    private static Brush Freeze(Brush b)
    {
        b.Freeze();
        return b;
    }

    private void UpdateAnimation()
    {
        if (!IsLoaded) return;
        if (IsAnimated && AnimationSettings.IsFull)
        {
            // Trace for 1.1 s, then hold the full line until the next beat.
            var beat = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever, Duration = TimeSpan.FromSeconds(2.8) };
            beat.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            beat.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.1)), AnimationSettings.EaseInOut));
            beat.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.8))));
            BeginAnimation(PhaseProperty, beat);
        }
        else
        {
            BeginAnimation(PhaseProperty, null);
            SetValue(PhaseProperty, 1d);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var s = Math.Min(double.IsInfinity(availableSize.Width) ? 32 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 32 : availableSize.Height);
        return new Size(s, s);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var r = size / 2;
        var phase = (double)GetValue(PhaseProperty);

        // A gentle "beat": the badge swells slightly while the spike is drawn.
        var swell = phase is > 0.35 and < 0.65 ? 1 + 0.035 * Math.Sin((phase - 0.35) / 0.3 * Math.PI) : 1;

        dc.DrawEllipse(RingBrush, null, c, r, r);
        var br = r * 0.6 * swell;
        dc.DrawEllipse(BadgeFill, new Pen(Ink, Math.Max(1, r * 0.055)), c, br, br);

        Point Map(Point p) => new(c.X + p.X * br, c.Y + p.Y * br);
        var thickness = Math.Max(1.2, r * 0.085);

        // Faint full line, then the traced part on top.
        var full = BuildPath(Pulse.Length - 1, 1, Map);
        dc.PushOpacity(phase >= 1 ? 1 : 0.25);
        dc.DrawGeometry(null, MakePen(thickness), full);
        dc.Pop();
        if (phase < 1)
        {
            var (count, fraction) = Progress(phase);
            dc.DrawGeometry(null, MakePen(thickness), BuildPath(count, fraction, Map));
        }
    }

    private static Pen MakePen(double thickness)
    {
        var pen = new Pen(Ink, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        return pen;
    }

    /// <summary>Converts a 0..1 phase into "whole segments + fraction of the next" along the polyline length.</summary>
    private static (int Segments, double Fraction) Progress(double phase)
    {
        double total = 0;
        for (var i = 1; i < Pulse.Length; i++) total += (Pulse[i] - Pulse[i - 1]).Length;
        var target = Math.Clamp(phase, 0, 1) * total;
        for (var i = 1; i < Pulse.Length; i++)
        {
            var len = (Pulse[i] - Pulse[i - 1]).Length;
            if (target <= len) return (i - 1, len <= 0 ? 0 : target / len);
            target -= len;
        }
        return (Pulse.Length - 1, 1);
    }

    private static StreamGeometry BuildPath(int segments, double fraction, Func<Point, Point> map)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(map(Pulse[0]), false, false);
            for (var i = 1; i <= segments && i < Pulse.Length; i++) ctx.LineTo(map(Pulse[i]), true, true);
            if (segments + 1 < Pulse.Length && fraction > 0)
            {
                var a = Pulse[segments];
                var b = Pulse[segments + 1];
                ctx.LineTo(map(new Point(a.X + (b.X - a.X) * fraction, a.Y + (b.Y - a.Y) * fraction)), true, true);
            }
        }
        g.Freeze();
        return g;
    }
}
