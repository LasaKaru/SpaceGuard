using System.Text.Json;
using System.Text.Json.Serialization;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Logging;
using SpaceGuard.Core.Services.Protection;

namespace SpaceGuard.Core.Services.Settings;

public interface ISettingsService
{
    AppSettings Current { get; }
    event EventHandler<AppSettings>? Changed;
    void Save();
    /// <summary>Mutate settings, persist and raise <see cref="Changed"/>.</summary>
    void Update(Action<AppSettings> mutate);
    void Export(string path);
    void Import(string path);
    void ResetToDefaults();
    string DataFolder { get; }
}

public sealed class JsonSettingsService : ISettingsService
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly object _gate = new();
    private readonly ILogService _log;
    private readonly string _file;

    public JsonSettingsService(ILogService log, string? dataFolder = null)
    {
        _log = log;
        DataFolder = dataFolder ?? Utilities.KnownPaths.AppDataFolder;
        _file = Path.Combine(DataFolder, "settings.json");
        Current = Load();
    }

    public string DataFolder { get; }
    public AppSettings Current { get; private set; }
    public event EventHandler<AppSettings>? Changed;

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(_file))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_file), JsonOptions);
                if (loaded is not null) return EnsureDefaults(loaded);
            }
        }
        catch (Exception ex)
        {
            _log.Error("Settings file was unreadable; a backup was kept and defaults are used.", ex);
            TryBackupCorrupt();
        }
        return EnsureDefaults(new AppSettings());
    }

    private void TryBackupCorrupt()
    {
        try { File.Copy(_file, _file + ".corrupt", overwrite: true); } catch { /* ignored */ }
    }

    internal static AppSettings EnsureDefaults(AppSettings s)
    {
        s.ProtectedRules ??= new();
        s.NeverClean ??= new();
        s.DefaultDrives ??= new();
        s.DisabledCategories ??= new();
        s.Schedule ??= new();
        s.Notifications ??= new();
        s.Updates ??= new();
        s.ServiceBackups ??= new();

        // Merge new built-in defaults without resurrecting ones the user deleted on purpose.
        if (!s.FirstRunCompleted || s.ProtectedRules.Count == 0)
        {
            foreach (var rule in DefaultProtectionRules.Create())
            {
                if (!s.ProtectedRules.Any(r => r.Type == rule.Type && string.Equals(r.Value, rule.Value, StringComparison.OrdinalIgnoreCase)))
                    s.ProtectedRules.Add(rule);
            }
        }

        if (string.IsNullOrWhiteSpace(s.DuplicateReviewFolder))
            s.DuplicateReviewFolder = Path.Combine(Utilities.KnownPaths.UserProfile, "SpaceGuard Review");
        if (s.MinTempFileAgeHours < 0) s.MinTempFileAgeHours = 24;
        s.FirstRunCompleted = true;
        return s;
    }

    public void Save()
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(DataFolder);
                var tmp = _file + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(Current, JsonOptions));
                File.Move(tmp, _file, overwrite: true);
            }
            catch (Exception ex)
            {
                _log.Error("Failed to save settings.", ex);
            }
        }
    }

    public void Update(Action<AppSettings> mutate)
    {
        lock (_gate) mutate(Current);
        Save();
        Changed?.Invoke(this, Current);
    }

    public void Export(string path)
    {
        // The password hash is never exported.
        var json = JsonSerializer.Serialize(Current, JsonOptions);
        var copy = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions)!;
        copy.PasswordHash = null;
        copy.PasswordSalt = null;
        copy.PasswordLockEnabled = false;
        copy.ServiceBackups = new();
        File.WriteAllText(path, JsonSerializer.Serialize(copy, JsonOptions));
    }

    public void Import(string path)
    {
        var imported = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOptions)
                       ?? throw new InvalidDataException("The file does not contain SpaceGuard settings.");
        lock (_gate)
        {
            // Keep local secrets/state.
            imported.PasswordHash = Current.PasswordHash;
            imported.PasswordSalt = Current.PasswordSalt;
            imported.PasswordLockEnabled = Current.PasswordLockEnabled;
            imported.ServiceBackups = Current.ServiceBackups;
            imported.LastScan = Current.LastScan;
            imported.LastScanReclaimableBytes = Current.LastScanReclaimableBytes;
            Current = EnsureDefaults(imported);
        }
        Save();
        Changed?.Invoke(this, Current);
    }

    public void ResetToDefaults()
    {
        lock (_gate)
        {
            var fresh = EnsureDefaults(new AppSettings());
            fresh.PasswordHash = Current.PasswordHash;
            fresh.PasswordSalt = Current.PasswordSalt;
            fresh.PasswordLockEnabled = Current.PasswordLockEnabled;
            fresh.ServiceBackups = Current.ServiceBackups;
            Current = fresh;
        }
        Save();
        Changed?.Invoke(this, Current);
    }
}
