using System;
using System.Windows.Media.Animation;
using SpaceGuard.Core.Models;

namespace SpaceGuard.App.Themes;

/// <summary>Global animation intensity used by every custom animation in the app.</summary>
public static class AnimationSettings
{
    public static AnimationLevel Level { get; set; } = AnimationLevel.Full;

    public static bool IsEnabled => Level != AnimationLevel.Off;

    public static bool IsFull => Level == AnimationLevel.Full;

    /// <summary>Scales a duration by the current level (Reduced = 50 %, Off = 0).</summary>
    public static TimeSpan Duration(double milliseconds) => Level switch
    {
        AnimationLevel.Off => TimeSpan.Zero,
        AnimationLevel.Reduced => TimeSpan.FromMilliseconds(milliseconds * 0.5),
        _ => TimeSpan.FromMilliseconds(milliseconds),
    };

    public static IEasingFunction EaseOut { get; } = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });
    public static IEasingFunction EaseInOut { get; } = Freeze(new CubicEase { EasingMode = EasingMode.EaseInOut });

    private static IEasingFunction Freeze(CubicEase ease)
    {
        ease.Freeze();
        return ease;
    }
}
