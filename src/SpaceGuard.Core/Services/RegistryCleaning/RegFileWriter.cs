using System.Globalization;
using System.Text;
using Microsoft.Win32;
using SpaceGuard.Core.Models;

namespace SpaceGuard.Core.Services.RegistryCleaning;

/// <summary>Writes standard "Windows Registry Editor Version 5.00" files, importable with regedit or reg.exe.</summary>
public static class RegFileWriter
{
    public const string Header = "Windows Registry Editor Version 5.00";
    public const string EntriesPrefix = "; Entries: ";

    public static string Build(IRegistryAccess reg, IReadOnlyList<RegistryIssue> issues, DateTime created)
    {
        var sb = new StringBuilder();
        sb.Append(Header).Append("\r\n\r\n");
        sb.Append("; SpaceGuard registry backup (").Append(Brand.Company).Append(")\r\n");
        sb.Append("; Created: ").Append(created.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append("\r\n");
        sb.Append(EntriesPrefix).Append(issues.Count.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        sb.Append("; Double-click this file (or use Restore in SpaceGuard) to put these entries back.\r\n\r\n");

        foreach (var issue in issues)
        {
            if (issue.IsWholeKey) WriteKey(sb, reg, issue.Hive, issue.KeyPath, issue.HiveName);
            else
            {
                sb.Append('[').Append(issue.HiveName).Append('\\').Append(issue.KeyPath).Append("]\r\n");
                WriteValue(sb, reg, issue.Hive, issue.KeyPath, issue.ValueName!);
                sb.Append("\r\n");
            }
        }
        return sb.ToString();
    }

    private static void WriteKey(StringBuilder sb, IRegistryAccess reg, RegHive hive, string path, string hiveName)
    {
        sb.Append('[').Append(hiveName).Append('\\').Append(path).Append("]\r\n");
        foreach (var name in reg.GetValueNames(hive, path)) WriteValue(sb, reg, hive, path, name);
        sb.Append("\r\n");
        foreach (var sub in reg.GetSubKeyNames(hive, path)) WriteKey(sb, reg, hive, $"{path}\\{sub}", hiveName);
    }

    private static void WriteValue(StringBuilder sb, IRegistryAccess reg, RegHive hive, string path, string name)
    {
        var line = FormatValue(name, reg.GetValueKind(hive, path, name), reg.GetValue(hive, path, name));
        if (line is not null) sb.Append(line).Append("\r\n");
    }

    /// <summary>One "name"=data line, or null when the value can't be represented.</summary>
    public static string? FormatValue(string name, RegistryValueKind kind, object? data)
    {
        var key = string.IsNullOrEmpty(name) ? "@" : $"\"{Escape(name)}\"";
        return kind switch
        {
            RegistryValueKind.String when data is string s => $"{key}=\"{Escape(s)}\"",
            RegistryValueKind.ExpandString when data is string s => $"{key}=hex(2):{Hex(Encoding.Unicode.GetBytes(s + "\0"))}",
            RegistryValueKind.MultiString when data is string[] parts => $"{key}=hex(7):{Hex(Encoding.Unicode.GetBytes(string.Concat(parts.Select(p => p + "\0")) + "\0"))}",
            RegistryValueKind.DWord when data is int i => $"{key}=dword:{unchecked((uint)i):x8}",
            RegistryValueKind.QWord when data is long l => $"{key}=hex(b):{Hex(BitConverter.GetBytes(l))}",
            RegistryValueKind.Binary when data is byte[] b => $"{key}=hex:{Hex(b)}",
            RegistryValueKind.None when data is byte[] b => $"{key}=hex(0):{Hex(b)}",
            _ when data is string s => $"{key}=\"{Escape(s)}\"",
            _ => null,
        };
    }

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string Hex(byte[] bytes) => string.Join(",", bytes.Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));

    /// <summary>Reads the entry count written in the header, or 0.</summary>
    public static int ReadEntryCount(string text)
    {
        foreach (var line in text.Split('\n').Take(10))
            if (line.StartsWith(EntriesPrefix, StringComparison.Ordinal) && int.TryParse(line[EntriesPrefix.Length..].Trim(), out var n)) return n;
        return 0;
    }
}
