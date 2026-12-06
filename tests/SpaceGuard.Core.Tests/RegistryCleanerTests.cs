using Microsoft.Win32;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.RegistryCleaning;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.Core.Tests;

/// <summary>In-memory registry: keys are "HIVE\path", values keep their kind.</summary>
internal sealed class FakeRegistry : IRegistryAccess
{
    private readonly Dictionary<string, Dictionary<string, (RegistryValueKind Kind, object Data)>> _keys = new(StringComparer.OrdinalIgnoreCase);

    private static string K(RegHive h, string p) => $"{h}\\{p.TrimEnd('\\')}";

    public FakeRegistry Key(RegHive hive, string path)
    {
        // Create the key and all parents.
        var parts = path.Split('\\');
        for (var i = 1; i <= parts.Length; i++)
        {
            var k = K(hive, string.Join('\\', parts.Take(i)));
            if (!_keys.ContainsKey(k)) _keys[k] = new Dictionary<string, (RegistryValueKind, object)>(StringComparer.OrdinalIgnoreCase);
        }
        return this;
    }

    public FakeRegistry Value(RegHive hive, string path, string name, object data, RegistryValueKind kind = RegistryValueKind.String)
    {
        Key(hive, path);
        _keys[K(hive, path)][name] = (kind, data);
        return this;
    }

    public bool KeyExists(RegHive hive, string path) => _keys.ContainsKey(K(hive, path));

    public IReadOnlyList<string> GetSubKeyNames(RegHive hive, string path)
    {
        var prefix = K(hive, path) + "\\";
        return _keys.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !k[prefix.Length..].Contains('\\'))
            .Select(k => k[prefix.Length..]).ToList();
    }

    public IReadOnlyList<string> GetValueNames(RegHive hive, string path) =>
        _keys.TryGetValue(K(hive, path), out var v) ? v.Keys.ToList() : new List<string>();

    public object? GetValue(RegHive hive, string path, string name) =>
        _keys.TryGetValue(K(hive, path), out var v) && v.TryGetValue(name, out var x) ? x.Data : null;

    public RegistryValueKind GetValueKind(RegHive hive, string path, string name) =>
        _keys.TryGetValue(K(hive, path), out var v) && v.TryGetValue(name, out var x) ? x.Kind : RegistryValueKind.Unknown;

    public void DeleteKeyTree(RegHive hive, string path)
    {
        var k = K(hive, path);
        foreach (var key in _keys.Keys.Where(x => x.Equals(k, StringComparison.OrdinalIgnoreCase) || x.StartsWith(k + "\\", StringComparison.OrdinalIgnoreCase)).ToList())
            _keys.Remove(key);
    }

    public void DeleteValue(RegHive hive, string path, string name)
    {
        if (_keys.TryGetValue(K(hive, path), out var v)) v.Remove(name);
    }
}

internal sealed class FakeProbe : IPathProbe
{
    public HashSet<string> Existing { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> OfflineDrives { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool Exists(string path) => Existing.Contains(path.TrimEnd('\\'));
    public bool IsDriveAvailable(string root) => !OfflineDrives.Contains(root);
}

internal sealed class MemorySettings : ISettingsService
{
    public MemorySettings(string dataFolder) => DataFolder = dataFolder;
    public AppSettings Current { get; } = new();
    public event EventHandler<AppSettings>? Changed { add { } remove { } }
    public void Save() { }
    public void Update(Action<AppSettings> mutate) => mutate(Current);
    public void Export(string path) { }
    public void Import(string path) { }
    public void ResetToDefaults() { }
    public string DataFolder { get; }
}

public class RegistryCleanerTests
{
    internal const RegHive LM = RegHive.LocalMachine;
    internal const RegHive CU = RegHive.CurrentUser;

    internal static (FakeRegistry Reg, FakeProbe Probe) Sample()
    {
        var reg = new FakeRegistry();
        var probe = new FakeProbe();
        probe.Existing.UnionWith(new[] { @"C:\Program Files\Good\good.exe", @"C:\Program Files\Good", @"C:\Windows\System32\shared.dll", @"C:\Tools\tool.exe" });

        // Obsolete software: uninstaller and folder gone.
        reg.Value(LM, RegistryScanner.Uninstall + @"\Gone", "DisplayName", "Gone App")
           .Value(LM, RegistryScanner.Uninstall + @"\Gone", "UninstallString", "\"C:\\Program Files\\Gone\\unins000.exe\" /SILENT")
           .Value(LM, RegistryScanner.Uninstall + @"\Gone", "InstallLocation", @"C:\Program Files\Gone\");
        // Healthy app.
        reg.Value(LM, RegistryScanner.Uninstall + @"\Good", "DisplayName", "Good App")
           .Value(LM, RegistryScanner.Uninstall + @"\Good", "UninstallString", @"C:\Program Files\Good\good.exe /uninstall");
        // MSI entry (never judged), and one on an unplugged drive (never judged).
        reg.Value(LM, RegistryScanner.Uninstall + @"\{MSI}", "DisplayName", "Msi App")
           .Value(LM, RegistryScanner.Uninstall + @"\{MSI}", "UninstallString", "MsiExec.exe /X{MSI}")
           .Value(LM, RegistryScanner.Uninstall + @"\{MSI}", "WindowsInstaller", 1, RegistryValueKind.DWord);
        reg.Value(LM, RegistryScanner.Uninstall + @"\Usb", "DisplayName", "Portable App")
           .Value(LM, RegistryScanner.Uninstall + @"\Usb", "UninstallString", @"E:\Apps\uninstall.exe");
        probe.OfflineDrives.Add(@"E:\");

        reg.Value(LM, RegistryScanner.SharedDlls, @"C:\Windows\System32\shared.dll", 1, RegistryValueKind.DWord)
           .Value(LM, RegistryScanner.SharedDlls, @"C:\Program Files\Gone\old.dll", 1, RegistryValueKind.DWord);
        reg.Value(LM, RegistryScanner.AppPaths + @"\gone.exe", "", @"C:\Program Files\Gone\gone.exe")
           .Value(LM, RegistryScanner.AppPaths + @"\tool.exe", "", @"C:\Tools\tool.exe");
        reg.Value(CU, RegistryScanner.Run, "GoneUpdater", "\"C:\\Program Files\\Gone\\update.exe\" --background")
           .Value(CU, RegistryScanner.Run, "Tool", @"C:\Tools\tool.exe")
           .Value(CU, RegistryScanner.Run, "Shell", "rundll32.exe shell32.dll,Something");
        reg.Value(CU, RegistryScanner.MuiCache, @"C:\Program Files\Gone\gone.exe.FriendlyAppName", "Gone")
           .Value(CU, RegistryScanner.MuiCache, @"C:\Tools\tool.exe.FriendlyAppName", "Tool")
           .Value(CU, RegistryScanner.MuiCache, "@shell32.dll,-1", "x");
        reg.Value(LM, RegistryScanner.Help, "gone.chm", @"C:\Program Files\Gone\Help");
        return (reg, probe);
    }

    [Fact]
    public void Scanner_finds_only_entries_pointing_at_missing_files()
    {
        var (reg, probe) = Sample();
        var issues = new RegistryScanner(reg, probe).Scan();

        Assert.Contains(issues, i => i.Kind == RegistryIssueKind.ObsoleteSoftware && i.Title == "Gone App" && i.IsWholeKey);
        Assert.Contains(issues, i => i.Kind == RegistryIssueKind.MissingSharedDll && i.ValueName!.EndsWith("old.dll"));
        Assert.Contains(issues, i => i.Kind == RegistryIssueKind.InvalidAppPath && i.Title == "gone.exe");
        Assert.Contains(issues, i => i.Kind == RegistryIssueKind.BrokenStartupEntry && i.ValueName == "GoneUpdater");
        Assert.Contains(issues, i => i.Kind == RegistryIssueKind.MuiCache && i.Title == "gone.exe");
        Assert.Contains(issues, i => i.Kind == RegistryIssueKind.MissingHelpFile && i.Title == "gone.chm");
        Assert.Equal(6, issues.Count);

        Assert.DoesNotContain(issues, i => i.Title is "Good App" or "Msi App" or "Portable App" or "tool.exe" or "Tool" or "Shell");
    }

    [Theory]
    [InlineData(@"C:\Missing\file.exe", true)]
    [InlineData(@"C:\Tools\tool.exe", false)]
    [InlineData(@"%WINDIR_NOT_SET_XYZ%\a.exe", false)]
    [InlineData(@"\\server\share\a.exe", false)]
    [InlineData("notepad.exe", false)]
    [InlineData(@"E:\Apps\a.exe", false)]
    [InlineData("", false)]
    public void IsMissing_is_conservative(string path, bool expected)
    {
        var (_, probe) = Sample();
        Assert.Equal(expected, RegistryPaths.IsMissing(path, probe));
    }

    [Theory]
    [InlineData(@"C:\Program Files\App\app.exe.FriendlyAppName", @"C:\Program Files\App\app.exe")]
    [InlineData(@"C:\a\b.exe.ApplicationCompany", @"C:\a\b.exe")]
    [InlineData("@shell32.dll,-1", null)]
    [InlineData("LangID", null)]
    public void MuiCache_names_are_parsed(string name, string? expected) => Assert.Equal(expected, RegistryScanner.MuiCachePath(name));

    [Fact]
    public void Safety_rules_limit_what_can_be_removed()
    {
        RegistryIssue Key(string path, RegistryIssueKind kind = RegistryIssueKind.ObsoleteSoftware) =>
            new() { Kind = kind, Hive = CU, KeyPath = path, Title = "t" };
        RegistryIssue Val(string path) => new() { Kind = RegistryIssueKind.BrokenStartupEntry, Hive = CU, KeyPath = path, ValueName = "x", Title = "t" };

        Assert.True(RegistrySafety.CanFix(Key(RegistryScanner.Uninstall + @"\App")));
        Assert.True(RegistrySafety.CanFix(Val(RegistryScanner.Run)));
        Assert.True(RegistrySafety.CanFix(Key(@"SOFTWARE\Contoso\Editor", RegistryIssueKind.AppLeftover)));

        Assert.False(RegistrySafety.CanFix(Key(RegistryScanner.Uninstall)));                       // the Uninstall key itself
        Assert.False(RegistrySafety.CanFix(Key(@"SOFTWARE\Microsoft\Office")));                    // not a scanner location
        Assert.False(RegistrySafety.CanFix(Key(@"SOFTWARE\Microsoft\Office", RegistryIssueKind.AppLeftover)));
        Assert.False(RegistrySafety.CanFix(Key(@"SOFTWARE\Classes\.txt", RegistryIssueKind.AppLeftover)));
        Assert.False(RegistrySafety.CanFix(Key(@"SOFTWARE\Google", RegistryIssueKind.AppLeftover))); // shared vendor root
        Assert.False(RegistrySafety.CanFix(Key(@"SYSTEM\CurrentControlSet\Services\X", RegistryIssueKind.AppLeftover)));
        Assert.False(RegistrySafety.CanFix(Val(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon")));
    }

    internal static RegistryCleanerService Service(FakeRegistry reg, FakeProbe probe, MemorySettings settings, List<string>? imported = null) =>
        new(reg, probe, settings, NullLogService.Instance,
            (file, _) => { imported?.Add(file); return Task.FromResult(new ProcessResult(0, "ok", "")); },
            () => new DateTime(2026, 12, 6, 10, 0, 0));

    [Fact]
    public async Task Fix_backs_up_then_removes_and_can_restore()
    {
        using var tmp = new TempDir();
        var (reg, probe) = Sample();
        var settings = new MemorySettings(tmp.Path);
        var imported = new List<string>();
        var service = Service(reg, probe, settings, imported);

        var issues = await service.ScanAsync();
        var result = await service.FixAsync(issues);

        Assert.Equal(issues.Count, result.Fixed);
        Assert.False(reg.KeyExists(LM, RegistryScanner.Uninstall + @"\Gone"));
        Assert.True(reg.KeyExists(LM, RegistryScanner.Uninstall + @"\Good"));
        Assert.DoesNotContain("GoneUpdater", reg.GetValueNames(CU, RegistryScanner.Run));
        Assert.Contains("Tool", reg.GetValueNames(CU, RegistryScanner.Run));

        var text = File.ReadAllText(result.BackupPath!);
        Assert.StartsWith(RegFileWriter.Header, text);
        Assert.Contains(@"[HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Gone]", text);
        Assert.Contains("\"DisplayName\"=\"Gone App\"", text);
        Assert.Contains("\"GoneUpdater\"=\"\\\"C:\\\\Program Files\\\\Gone\\\\update.exe\\\" --background\"", text);

        var backup = Assert.Single(service.GetBackups());
        Assert.Equal(issues.Count, backup.Entries);
        Assert.True((await service.RestoreAsync(backup)).Success);
        Assert.Equal(backup.Path, Assert.Single(imported));
    }

    [Fact]
    public async Task Fix_skips_entries_that_changed_since_the_scan()
    {
        using var tmp = new TempDir();
        var (reg, probe) = Sample();
        var service = Service(reg, probe, new MemorySettings(tmp.Path));
        var issues = await service.ScanAsync();

        probe.Existing.Add(@"C:\Program Files\Gone\update.exe"); // the program came back
        var result = await service.FixAsync(issues);

        Assert.Equal(1, result.Skipped);
        Assert.Contains("GoneUpdater", reg.GetValueNames(CU, RegistryScanner.Run));
    }

    [Fact]
    public async Task Dry_run_writes_backup_but_changes_nothing()
    {
        using var tmp = new TempDir();
        var (reg, probe) = Sample();
        var settings = new MemorySettings(tmp.Path);
        settings.Current.DryRunMode = true;
        var service = Service(reg, probe, settings);

        var result = await service.FixAsync(await service.ScanAsync());

        Assert.True(result.DryRun);
        Assert.True(reg.KeyExists(LM, RegistryScanner.Uninstall + @"\Gone"));
    }

    [Fact]
    public async Task Ignored_entries_are_hidden()
    {
        using var tmp = new TempDir();
        var (reg, probe) = Sample();
        var service = Service(reg, probe, new MemorySettings(tmp.Path));
        var first = await service.ScanAsync();
        service.Ignore(first[0]);
        Assert.Equal(first.Count - 1, (await service.ScanAsync()).Count);
    }

    [Theory]
    [InlineData(RegistryValueKind.String, "a\\b\"c", "\"n\"=\"a\\\\b\\\"c\"")]
    [InlineData(RegistryValueKind.DWord, 10, "\"n\"=dword:0000000a")]
    [InlineData(RegistryValueKind.DWord, -1, "\"n\"=dword:ffffffff")]
    [InlineData(RegistryValueKind.ExpandString, "%A%", "\"n\"=hex(2):25,00,41,00,25,00,00,00")]
    public void Reg_values_are_formatted(RegistryValueKind kind, object data, string expected) =>
        Assert.Equal(expected, RegFileWriter.FormatValue("n", kind, data));

    [Fact]
    public void Reg_default_multi_qword_and_binary_values()
    {
        Assert.Equal("@=\"x\"", RegFileWriter.FormatValue("", RegistryValueKind.String, "x"));
        Assert.Equal("\"m\"=hex(7):61,00,00,00,62,00,00,00,00,00", RegFileWriter.FormatValue("m", RegistryValueKind.MultiString, new[] { "a", "b" }));
        Assert.Equal("\"q\"=hex(b):01,00,00,00,00,00,00,00", RegFileWriter.FormatValue("q", RegistryValueKind.QWord, 1L));
        Assert.Equal("\"b\"=hex:de,ad", RegFileWriter.FormatValue("b", RegistryValueKind.Binary, new byte[] { 0xde, 0xad }));
    }

    [Theory]
    [InlineData(@"C:\my.executables\app.exe --x", @"C:\my.executables\app.exe", "--x")]
    [InlineData(@"C:\Tools\run.cmd arg", @"C:\Tools\run.cmd", "arg")]
    public void CommandLine_split_handles_dotted_folders(string command, string file, string args)
    {
        Assert.Equal((file, args), CommandLine.Split(command));
    }
}
