using System.Text.Json.Serialization;

namespace SpaceGuard.Core.Models;

public enum ThemeMode
{
    System,
    Dark,
    Light,
}

public enum AnimationLevel
{
    Full,
    Reduced,
    Off,
}

public enum ScheduleFrequency
{
    Daily,
    Weekly,
    Monthly,
}

public enum ScheduleAction
{
    /// <summary>Scan and notify only. Nothing is deleted.</summary>
    ScanAndNotify,
    /// <summary>Automatically clean Safe categories only (explicitly authorized by the user).</summary>
    CleanSafeCategories,
}

public enum ProtectionRuleType
{
    /// <summary>A folder and everything inside it.</summary>
    Folder,
    /// <summary>Any folder with this name, anywhere (e.g. node_modules). Wildcards allowed.</summary>
    FolderName,
    /// <summary>File name pattern, e.g. *.pfx.</summary>
    FilePattern,
}

public sealed class ProtectedRule
{
    public string Value { get; set; } = string.Empty;
    public ProtectionRuleType Type { get; set; } = ProtectionRuleType.Folder;
    public bool IsEnabled { get; set; } = true;
    public bool IsDefault { get; set; }
    public string? Description { get; set; }

    public ProtectedRule Clone() => (ProtectedRule)MemberwiseClone();
}

public sealed class ScheduleSettings
{
    public bool Enabled { get; set; }
    public ScheduleFrequency Frequency { get; set; } = ScheduleFrequency.Weekly;
    public DayOfWeek DayOfWeek { get; set; } = DayOfWeek.Sunday;
    public int DayOfMonth { get; set; } = 1;
    public int Hour { get; set; } = 10;
    public int Minute { get; set; }
    public ScheduleAction Action { get; set; } = ScheduleAction.ScanAndNotify;
    /// <summary>Also register a Windows Task Scheduler task so it runs even when SpaceGuard is closed.</summary>
    public bool UseTaskScheduler { get; set; } = true;
    public DateTime? LastRun { get; set; }
}

public sealed class NotificationSettings
{
    public bool OnCleanComplete { get; set; } = true;
    public bool OnScheduledScan { get; set; } = true;
    public bool LowSpaceWarning { get; set; } = true;
    /// <summary>Warn when the system drive drops below this percentage free.</summary>
    public int LowSpaceThresholdPercent { get; set; } = 10;
    /// <summary>Windows 11-style toast notifications with action buttons; off = classic tray balloons.</summary>
    public bool UseWindowsNotifications { get; set; } = true;
}

public sealed class UpdateSettings
{
    /// <summary>Look for a newer release on GitHub about once a day.</summary>
    public bool AutoCheck { get; set; } = true;
    public DateTime? LastCheck { get; set; }
    /// <summary>A version the user chose to skip; no reminders until a newer one appears.</summary>
    public string? SkippedVersion { get; set; }
}

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;

    // Appearance
    public ThemeMode Theme { get; set; } = ThemeMode.System;
    public string AccentColor { get; set; } = "#3B82F6";
    public AnimationLevel Animations { get; set; } = AnimationLevel.Full;
    public string Language { get; set; } = "en";

    // Scanning
    public List<string> DefaultDrives { get; set; } = new();
    public List<string> DisabledCategories { get; set; } = new();
    /// <summary>Temporary files younger than this are left alone (they may be in use).</summary>
    public int MinTempFileAgeHours { get; set; } = 24;

    // Safety
    public List<ProtectedRule> ProtectedRules { get; set; } = new();
    /// <summary>Exact files/folders the user never wants touched.</summary>
    public List<string> NeverClean { get; set; } = new();
    /// <summary>Registry entries the user chose to keep ("Ignore").</summary>
    public List<string> RegistryIgnore { get; set; } = new();
    public bool DryRunMode { get; set; }
    public bool UseRecycleBinForUserFiles { get; set; } = true;
    public bool UseRecycleBinForSystemCleanup { get; set; }
    public bool PasswordLockEnabled { get; set; }
    public string? PasswordHash { get; set; }
    public string? PasswordSalt { get; set; }
    public string DuplicateReviewFolder { get; set; } = string.Empty;

    // Behaviour
    public bool StartWithWindows { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public bool ShowTrayIcon { get; set; } = true;
    public ScheduleSettings Schedule { get; set; } = new();
    public NotificationSettings Notifications { get; set; } = new();
    public UpdateSettings Updates { get; set; } = new();

    // State
    public DateTime? LastScan { get; set; }
    public long LastScanReclaimableBytes { get; set; }
    public Dictionary<string, string> ServiceBackups { get; set; } = new();
    public bool FirstRunCompleted { get; set; }
    /// <summary>The welcome tour version last shown (0 = never).</summary>
    public int WelcomeTourVersion { get; set; }

    [JsonIgnore]
    public bool HasPassword => PasswordLockEnabled && !string.IsNullOrEmpty(PasswordHash);
}
