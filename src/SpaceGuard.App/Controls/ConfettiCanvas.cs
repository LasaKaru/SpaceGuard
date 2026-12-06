using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using SpaceGuard.App.Themes;

namespace SpaceGuard.App.Controls;

/// <summary>A short, soft burst of confetti when cleaning succeeds. Only with Full animations.</summary>
public sealed class ConfettiCanvas : Canvas
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(ConfettiCanvas), new PropertyMetadata(false, OnActiveChanged));

    private static readonly Random Rng = new();

    public ConfettiCanvas()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }

    private static void OnActiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true) ((ConfettiCanvas)d).Burst();
    }

    public void Burst()
    {
        if (!AnimationSettings.IsFull || ActualWidth < 10) return;
        Children.Clear();

        var accent = TryFindResource("Brush.Accent") as SolidColorBrush;
        var palette = new[]
        {
            accent?.Color ?? Color.FromRgb(0x3B, 0x82, 0xF6),
            Color.FromRgb(0x34, 0xD3, 0x99),
            Color.FromRgb(0xFB, 0xBF, 0x24),
            Color.FromRgb(0x60, 0xA5, 0xFA),
            Color.FromRgb(0xF4, 0x72, 0xB6),
            Color.FromRgb(0xA7, 0x8B, 0xFA),
        };

        var originX = ActualWidth / 2;
        var originY = ActualHeight * 0.35;
        for (var i = 0; i < 70; i++)
        {
            var brush = new SolidColorBrush(palette[Rng.Next(palette.Length)]);
            brush.Freeze();
            Shape piece = Rng.NextDouble() < 0.35
                ? new Ellipse { Width = 7, Height = 7, Fill = brush }
                : new Rectangle { Width = 6, Height = 11, RadiusX = 1.5, RadiusY = 1.5, Fill = brush };

            var translate = new TranslateTransform(originX, originY);
            var rotate = new RotateTransform(Rng.Next(360));
            var group = new TransformGroup();
            group.Children.Add(rotate);
            group.Children.Add(translate);
            piece.RenderTransform = group;
            piece.RenderTransformOrigin = new Point(0.5, 0.5);
            Children.Add(piece);

            var angle = Rng.NextDouble() * Math.PI * 2;
            var power = 140 + Rng.NextDouble() * 260;
            var duration = TimeSpan.FromMilliseconds(1300 + Rng.Next(900));
            var dx = Math.Cos(angle) * power;
            var dy = Math.Sin(angle) * power * 0.6 - 120;

            translate.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(originX, originX + dx, duration) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
            translate.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimationUsingKeyFrames
                {
                    Duration = duration,
                    KeyFrames =
                    {
                        new EasingDoubleKeyFrame(originY + dy, KeyTime.FromPercent(0.35), new QuadraticEase { EasingMode = EasingMode.EaseOut }),
                        new EasingDoubleKeyFrame(originY + dy + 420, KeyTime.FromPercent(1), new QuadraticEase { EasingMode = EasingMode.EaseIn }),
                    },
                });
            rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(rotate.Angle, rotate.Angle + Rng.Next(-540, 540), duration));

            var fade = new DoubleAnimation(1, 0, duration) { BeginTime = TimeSpan.FromMilliseconds(duration.TotalMilliseconds * 0.55) };
            var p = piece;
            fade.Completed += (_, _) => Children.Remove(p);
            piece.BeginAnimation(OpacityProperty, fade);
        }
    }
}
