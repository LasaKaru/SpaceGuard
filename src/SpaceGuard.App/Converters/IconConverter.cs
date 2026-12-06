using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Data;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;
using SpaceGuard.ViewModels.Abstractions;

namespace SpaceGuard.App.Converters;

/// <summary>
/// Maps icon keys (and a few enums) to Segoe Fluent Icons / Segoe MDL2 Assets glyphs.
/// All icons live here so they can be swapped in one place.
/// </summary>
public sealed class IconConverter : IValueConverter
{
    public static readonly IReadOnlyDictionary<string, string> Glyphs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Home"] = "",
        ["Sparkle"] = "\uE735",
        ["Copy"] = "",
        ["LargeFile"] = "",
        ["Chart"] = "",
        ["Speed"] = "",
        ["Shield"] = "",
        ["Settings"] = "",
        ["Search"] = "",
        ["Delete"] = "",
        ["Recycle"] = "",
        ["Folder"] = "",
        ["FolderOpen"] = "",
        ["Refresh"] = "",
        ["Close"] = "",
        ["Check"] = "",
        ["ChevronDown"] = "",
        ["ChevronUp"] = "",
        ["ChevronRight"] = "",
        ["ChevronLeft"] = "",
        ["Warning"] = "",
        ["Info"] = "",
        ["Lock"] = "",
        ["Unlock"] = "",
        ["History"] = "",
        ["Calendar"] = "",
        ["Document"] = "",
        ["File"] = "",
        ["Image"] = "",
        ["Video"] = "",
        ["Audio"] = "",
        ["Disk"] = "",
        ["Drive"] = "",
        ["Bolt"] = "",
        ["Power"] = "",
        ["Color"] = "",
        ["Add"] = "",
        ["Remove"] = "",
        ["Filter"] = "",
        ["Export"] = "",
        ["Import"] = "",
        ["Temp"] = "",
        ["Windows"] = "",
        ["Update"] = "",
        ["Network"] = "",
        ["Log"] = "",
        ["Bug"] = "",
        ["Gpu"] = "",
        ["Browser"] = "",
        ["Package"] = "",
        ["Moon"] = "",
        ["Restore"] = "",
        ["Chip"] = "",
        ["Play"] = "",
        ["Archive"] = "",
        ["App"] = "",
        ["Admin"] = "",
        ["Code"] = "",
        ["Cloud"] = "",
        ["Clock"] = "",
        ["Eye"] = "",
    };

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value switch
        {
            null => parameter?.ToString() ?? "File",
            FileKind kind => kind switch
            {
                FileKind.Image => "Image",
                FileKind.Video => "Video",
                FileKind.Audio => "Audio",
                FileKind.Document => "Document",
                FileKind.Archive => "Archive",
                FileKind.DiskImage => "Disk",
                FileKind.Executable => "App",
                FileKind.Code => "Code",
                _ => "File",
            },
            NotificationKind n => n switch
            {
                NotificationKind.Success => "Check",
                NotificationKind.Warning => "Warning",
                NotificationKind.Error => "Warning",
                _ => "Info",
            },
            RiskLevel r => r switch
            {
                RiskLevel.Safe => "Check",
                RiskLevel.Review => "Eye",
                _ => "Warning",
            },
            _ => value.ToString() ?? "File",
        };
        return Glyphs.TryGetValue(key, out var glyph) ? glyph : Glyphs["File"];
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
