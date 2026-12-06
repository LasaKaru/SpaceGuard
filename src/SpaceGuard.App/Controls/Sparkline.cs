using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace SpaceGuard.App.Controls;

/// <summary>Minimal line + area chart for a short series (e.g. free space per day).</summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IEnumerable<double>), typeof(Sparkline), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(Sparkline), new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(Sparkline), new FrameworkPropertyMetadata(2d, FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable<double>? Values { get => (IEnumerable<double>?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var values = Values?.ToList();
        var w = ActualWidth;
        var h = ActualHeight;
        if (values is null || values.Count < 2 || w <= 0 || h <= 0) return;

        var min = values.Min();
        var max = values.Max();
        var flat = max - min < 1e-9;
        var pad = StrokeThickness + 2;

        Point At(int i)
        {
            var x = pad + i * (w - 2 * pad) / (values.Count - 1);
            var y = flat ? h / 2 : pad + (1 - (values[i] - min) / (max - min)) * (h - 2 * pad);
            return new Point(x, y);
        }

        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            ctx.BeginFigure(At(0), false, false);
            for (var i = 1; i < values.Count; i++) ctx.LineTo(At(i), true, true);
        }
        line.Freeze();

        var area = new StreamGeometry();
        using (var ctx = area.Open())
        {
            ctx.BeginFigure(new Point(At(0).X, h), true, true);
            for (var i = 0; i < values.Count; i++) ctx.LineTo(At(i), false, true);
            ctx.LineTo(new Point(At(values.Count - 1).X, h), false, false);
        }
        area.Freeze();

        var fillColor = Stroke is SolidColorBrush s ? s.Color : Colors.DodgerBlue;
        var fill = new LinearGradientBrush(Color.FromArgb(70, fillColor.R, fillColor.G, fillColor.B), Color.FromArgb(0, fillColor.R, fillColor.G, fillColor.B), 90);
        fill.Freeze();
        dc.DrawGeometry(fill, null, area);

        // Not frozen: the theme brush animates its colour in place and the line should follow.
        var pen = new Pen(Stroke, StrokeThickness) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, pen, line);

        var last = At(values.Count - 1);
        dc.DrawEllipse(Stroke, null, last, StrokeThickness + 1.5, StrokeThickness + 1.5);
    }
}
