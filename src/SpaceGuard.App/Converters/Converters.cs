using System;
using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;
using SpaceGuard.ViewModels.Abstractions;
using SpaceGuard.ViewModels.Infrastructure;

namespace SpaceGuard.App.Converters;

internal static class ConverterHelpers
{
    public static bool IsInverted(object? parameter) =>
        parameter is string s && s.Equals("invert", StringComparison.OrdinalIgnoreCase);

    public static object Resource(string key) => Application.Current.TryFindResource(key) ?? Brushes.Gray;
}

/// <summary>long/double bytes → "12.3 GB".</summary>
public sealed class BytesConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        long l => ByteSize.Format(l),
        int i => ByteSize.Format(i),
        double d => ByteSize.Format(d),
        _ => "0 B",
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value is true;
        if (ConverterHelpers.IsInverted(parameter)) flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is Visibility.Visible;
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

/// <summary>null / empty string → Collapsed (or Visible with "invert").</summary>
public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var has = value is string s ? !string.IsNullOrWhiteSpace(s) : value is not null;
        if (ConverterHelpers.IsInverted(parameter)) has = !has;
        return has ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Count &gt; 0 → Visible. "invert" shows the element only when the count is zero (empty states).</summary>
public sealed class CountToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var count = value switch
        {
            int i => i,
            long l => l,
            ICollection c => c.Count,
            _ => 0,
        };
        var visible = count > 0;
        if (ConverterHelpers.IsInverted(parameter)) visible = !visible;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>value.ToString() == parameter → Visible. Prefix the parameter with "!" to invert. "A|B" matches either.</summary>
public sealed class EqualsToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var p = parameter?.ToString() ?? string.Empty;
        var invert = p.StartsWith('!');
        if (invert) p = p[1..];
        var text = value?.ToString() ?? string.Empty;
        var match = Array.Exists(p.Split('|'), x => x.Equals(text, StringComparison.OrdinalIgnoreCase));
        return match ^ invert ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Enum ↔ RadioButton.IsChecked.</summary>
public sealed class EnumToBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not true || parameter is null) return Binding.DoNothing;
        var type = Nullable.GetUnderlyingType(targetType) ?? targetType;
        return type.IsEnum ? Enum.Parse(type, parameter.ToString()!, true) : parameter;
    }
}

public sealed class RiskToBrushConverter : IValueConverter
{
    public bool Subtle { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value switch
        {
            RiskLevel.Safe => "Brush.Success",
            RiskLevel.Review => "Brush.Warning",
            RiskLevel.Advanced => "Brush.Danger",
            _ => "Brush.TextSecondary",
        };
        return ConverterHelpers.Resource(Subtle ? key + "Subtle" : key);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class RiskToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        RiskLevel.Safe => "Safe",
        RiskLevel.Review => "Review",
        RiskLevel.Advanced => "Advanced",
        _ => string.Empty,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Drive usage % → accent / warning / danger.</summary>
public sealed class UsageToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var percent = value is double d ? d : 0;
        return ConverterHelpers.Resource(percent >= 93 ? "Brush.Danger" : percent >= 85 ? "Brush.Warning" : "Brush.Accent");
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class NotificationKindToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => ConverterHelpers.Resource(value switch
    {
        NotificationKind.Success => "Brush.Success",
        NotificationKind.Warning => "Brush.Warning",
        NotificationKind.Error => "Brush.Danger",
        _ => "Brush.Accent",
    });

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class StatusToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => ConverterHelpers.Resource(value switch
    {
        StartupImpact.High or DiskHealthStatus.Unhealthy or ItemStatus.Failed => "Brush.Danger",
        StartupImpact.Medium or DiskHealthStatus.Warning or ItemStatus.Skipped => "Brush.Warning",
        StartupImpact.Low or DiskHealthStatus.Healthy or ItemStatus.Removed => "Brush.Success",
        _ => "Brush.TextTertiary",
    });

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class RelativeTimeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        DateTime dt => Format.Relative(dt),
        _ => "Never",
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Hex string → SolidColorBrush (accent swatches).</summary>
public sealed class HexToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var color = Themes.ThemeService.ParseColor(value?.ToString() ?? string.Empty, Colors.Gray);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Equality of two bound values (selected accent swatch).</summary>
public sealed class EqualityMultiConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values.Length == 2 && string.Equals(values[0]?.ToString(), values[1]?.ToString(), StringComparison.OrdinalIgnoreCase);

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) => Array.Empty<object>();
}

/// <summary>Percentage (0-100) → 0..1 for ScaleTransform-based bars.</summary>
public sealed class PercentToRatioConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double d ? Math.Clamp(d / 100d, 0, 1) : 0d;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
