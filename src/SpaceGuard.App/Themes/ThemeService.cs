using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using SpaceGuard.Core.Models;
using SpaceGuard.ViewModels.Abstractions;

namespace SpaceGuard.App.Themes;

/// <summary>
/// Owns every theme brush. Brushes are created once and their colours are animated on theme
/// or accent changes, so switching themes is a smooth cross-fade instead of a hard swap.
/// </summary>
public sealed class ThemeService : IThemeService
{
    private ThemeMode _mode = ThemeMode.System;
    private string _accent = "#3B82F6";
    private bool _initialized;

    public bool IsDark { get; private set; } = true;

    public event EventHandler? ThemeChanged;

    private static readonly Dictionary<string, ImageSource> Images = new();

    private static ImageSource LoadImage(string relative)
    {
        if (Images.TryGetValue(relative, out var cached)) return cached;
        var image = new System.Windows.Media.Imaging.BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri($"pack://application:,,,/{relative}", UriKind.Absolute);
        image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return Images[relative] = image;
    }

    public void Apply(ThemeMode mode, string accentHex, AnimationLevel animations)
    {
        _mode = mode;
        _accent = accentHex;
        AnimationSettings.Level = animations;
        IsDark = mode switch
        {
            ThemeMode.Dark => true,
            ThemeMode.Light => false,
            _ => IsSystemDark(),
        };

        var palette = BuildPalette(IsDark, ParseColor(accentHex, Color.FromRgb(0x3B, 0x82, 0xF6)));
        var resources = Application.Current.Resources;
        var duration = _initialized ? AnimationSettings.Duration(380) : TimeSpan.Zero;

        foreach (var (key, color) in palette)
        {
            if (resources[key] is SolidColorBrush brush && !brush.IsFrozen)
            {
                if (duration == TimeSpan.Zero)
                {
                    brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
                    brush.Color = color;
                }
                else
                {
                    brush.BeginAnimation(SolidColorBrush.ColorProperty,
                        new ColorAnimation(color, duration) { EasingFunction = AnimationSettings.EaseInOut });
                }
            }
            else
            {
                resources[key] = new SolidColorBrush(color);
            }

            resources[key.Replace("Brush.", "Color.")] = color;
        }

        if (!_initialized)
        {
            _initialized = true;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        }

        // Brand artwork: navy wordmark on light themes, light wordmark on dark themes.
        resources["Image.BrandLogo"] = LoadImage(IsDark ? "Assets/HelaO2-logo-light.png" : "Assets/HelaO2-logo.png");

        foreach (Window w in Application.Current.Windows) ApplyTitleBar(w);
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_mode != ThemeMode.System || e.Category != UserPreferenceCategory.General) return;
        Application.Current?.Dispatcher.BeginInvoke(() => Apply(_mode, _accent, AnimationSettings.Level));
    }

    public static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>Dark title bar / border on Windows 10 20H1+ and 11, matching the theme.</summary>
    public void ApplyTitleBar(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            var dark = IsDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
            var round = 2; // DWMWCP_ROUND (Windows 11)
            DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
        }
        catch
        {
            // Not supported on this Windows version.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static Color ParseColor(string hex, Color fallback)
    {
        try
        {
            return ColorConverter.ConvertFromString(hex) is Color c ? c : fallback;
        }
        catch (FormatException)
        {
            return fallback;
        }
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        (byte)(a.A + (b.A - a.A) * t),
        (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t),
        (byte)(a.B + (b.B - a.B) * t));

    private static Color Alpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);
    private static Color Hex(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static IEnumerable<(string Key, Color Color)> BuildPalette(bool dark, Color accent)
    {
        var white = Colors.White;
        var black = Colors.Black;

        if (dark)
        {
            yield return ("Brush.Window", Hex(0xFF0B1220));
            yield return ("Brush.Sidebar", Hex(0xFF0E1627));
            yield return ("Brush.Card", Hex(0xFF141E31));
            yield return ("Brush.CardHover", Hex(0xFF19253C));
            yield return ("Brush.CardBorder", Hex(0xFF213049));
            yield return ("Brush.Elevated", Hex(0xFF172238));
            yield return ("Brush.Text", Hex(0xFFE7EDF7));
            yield return ("Brush.TextSecondary", Hex(0xFF9AA8BF));
            yield return ("Brush.TextTertiary", Hex(0xFF68778F));
            yield return ("Brush.Divider", Hex(0xFF222F46));
            yield return ("Brush.ControlFill", Hex(0xFF1A2539));
            yield return ("Brush.ControlFillHover", Hex(0xFF223049));
            yield return ("Brush.ControlBorder", Hex(0xFF2B3A56));
            yield return ("Brush.Overlay", Hex(0xB3050A14));
            yield return ("Brush.HoverOverlay", Hex(0x12FFFFFF));
            yield return ("Brush.PressedOverlay", Hex(0x22FFFFFF));
            yield return ("Brush.Track", Hex(0xFF223049));
            yield return ("Brush.Skeleton", Hex(0xFF1D2940));
            yield return ("Brush.Success", Hex(0xFF34D399));
            yield return ("Brush.Warning", Hex(0xFFFBBF24));
            yield return ("Brush.Danger", Hex(0xFFF87171));
            yield return ("Brush.SuccessSubtle", Hex(0x2634D399));
            yield return ("Brush.WarningSubtle", Hex(0x26FBBF24));
            yield return ("Brush.DangerSubtle", Hex(0x26F87171));
            yield return ("Brush.Accent", accent);
            yield return ("Brush.AccentHover", Mix(accent, white, 0.12));
            yield return ("Brush.AccentPressed", Mix(accent, black, 0.15));
            yield return ("Brush.AccentSubtle", Alpha(accent, 0x2E));
            yield return ("Brush.AccentText", Mix(accent, white, 0.35));
            yield return ("Brush.OnAccent", white);
            yield return ("Brush.Shadow", Hex(0xFF000000));
        }
        else
        {
            yield return ("Brush.Window", Hex(0xFFF3F6FB));
            yield return ("Brush.Sidebar", Hex(0xFFEAF0F7));
            yield return ("Brush.Card", Hex(0xFFFFFFFF));
            yield return ("Brush.CardHover", Hex(0xFFF9FBFE));
            yield return ("Brush.CardBorder", Hex(0xFFE2E8F0));
            yield return ("Brush.Elevated", Hex(0xFFFFFFFF));
            yield return ("Brush.Text", Hex(0xFF0F172A));
            yield return ("Brush.TextSecondary", Hex(0xFF475569));
            yield return ("Brush.TextTertiary", Hex(0xFF8A99AE));
            yield return ("Brush.Divider", Hex(0xFFE2E8F0));
            yield return ("Brush.ControlFill", Hex(0xFFF1F5F9));
            yield return ("Brush.ControlFillHover", Hex(0xFFE7EDF4));
            yield return ("Brush.ControlBorder", Hex(0xFFCBD5E1));
            yield return ("Brush.Overlay", Hex(0x660F172A));
            yield return ("Brush.HoverOverlay", Hex(0x0A0F172A));
            yield return ("Brush.PressedOverlay", Hex(0x160F172A));
            yield return ("Brush.Track", Hex(0xFFE2E8F0));
            yield return ("Brush.Skeleton", Hex(0xFFE6ECF4));
            yield return ("Brush.Success", Hex(0xFF059669));
            yield return ("Brush.Warning", Hex(0xFFD97706));
            yield return ("Brush.Danger", Hex(0xFFDC2626));
            yield return ("Brush.SuccessSubtle", Hex(0x1A059669));
            yield return ("Brush.WarningSubtle", Hex(0x1AD97706));
            yield return ("Brush.DangerSubtle", Hex(0x1ADC2626));
            yield return ("Brush.Accent", accent);
            yield return ("Brush.AccentHover", Mix(accent, black, 0.08));
            yield return ("Brush.AccentPressed", Mix(accent, black, 0.18));
            yield return ("Brush.AccentSubtle", Alpha(accent, 0x1F));
            yield return ("Brush.AccentText", Mix(accent, black, 0.12));
            yield return ("Brush.OnAccent", white);
            yield return ("Brush.Shadow", Hex(0xFF64748B));
        }
    }
}
