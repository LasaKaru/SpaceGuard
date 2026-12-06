using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using SpaceGuard.App.Themes;

namespace SpaceGuard.App.Controls;

/// <summary>ContentControl with a fade + slight slide whenever the page changes.</summary>
public sealed class AnimatedContentControl : ContentControl
{
    private readonly TranslateTransform _translate = new();

    public AnimatedContentControl()
    {
        RenderTransform = _translate;
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        var duration = AnimationSettings.Duration(260);
        if (duration == TimeSpan.Zero || oldContent is null) return;

        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = AnimationSettings.EaseOut });
        _translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, duration) { EasingFunction = AnimationSettings.EaseOut });
    }
}
