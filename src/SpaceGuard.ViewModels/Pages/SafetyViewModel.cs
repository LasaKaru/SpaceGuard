using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Protection;
using SpaceGuard.Core.Services.Security;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Utilities;
using SpaceGuard.ViewModels.Abstractions;
using SpaceGuard.ViewModels.Dialogs;
using SpaceGuard.ViewModels.Infrastructure;

namespace SpaceGuard.ViewModels.Pages;

public sealed partial class ProtectedRuleViewModel : ObservableObject
{
    private readonly SafetyViewModel _owner;

    public ProtectedRuleViewModel(ProtectedRule model, SafetyViewModel owner)
    {
        Model = model;
        _owner = owner;
        _isEnabled = model.IsEnabled;
    }

    public ProtectedRule Model { get; }
    public string Value => Model.Value;
    public string DisplayValue => Model.Type == ProtectionRuleType.Folder ? PathUtil.Normalize(Model.Value) : Model.Value;
    public string? Description => Model.Description;
    public bool IsDefault => Model.IsDefault;
    public ProtectionRuleType Type => Model.Type;
    public string TypeText => Model.Type switch
    {
        ProtectionRuleType.Folder => "Folder",
        ProtectionRuleType.FolderName => "Folder name",
        _ => "File pattern",
    };

    [ObservableProperty] private bool _isEnabled;

    partial void OnIsEnabledChanged(bool value)
    {
        Model.IsEnabled = value;
        _owner.SaveRules();
    }
}

public sealed partial class SafetyViewModel : ObservableObject, IPageViewModel
{
    private readonly ISettingsService _settings;
    private readonly IProtectionService _protection;
    private readonly IPasswordService _passwords;
    private readonly IDialogService _dialogs;
    private readonly IFilePickerService _files;
    private readonly IToastService _toasts;
    private readonly IMessenger _messenger;
    private bool _loading;

    public SafetyViewModel(ISettingsService settings, IProtectionService protection, IPasswordService passwords, IDialogService dialogs,
        IFilePickerService files, IToastService toasts, IMessenger messenger)
    {
        _settings = settings;
        _protection = protection;
        _passwords = passwords;
        _dialogs = dialogs;
        _files = files;
        _toasts = toasts;
        _messenger = messenger;
        Load();
    }

    public ObservableCollection<ProtectedRuleViewModel> FolderRules { get; } = new();
    public ObservableCollection<ProtectedRuleViewModel> NameRules { get; } = new();
    public ObservableCollection<string> NeverClean { get; } = new();

    [ObservableProperty] private bool _dryRunMode;
    [ObservableProperty] private bool _useRecycleBinForSystemCleanup;
    [ObservableProperty] private bool _useRecycleBinForUserFiles;
    [ObservableProperty] private int _minTempFileAgeHours;
    [ObservableProperty] private bool _hasPassword;
    [ObservableProperty] private int _activeRuleCount;

    [ObservableProperty] private string _testPath = string.Empty;
    [ObservableProperty] private string? _testResult;
    [ObservableProperty] private bool? _testIsProtected;

    public IReadOnlyList<EnumOption<int>> TempAgeOptions { get; } = new List<EnumOption<int>>
    {
        new(1, "1 hour"),
        new(24, "1 day (recommended)"),
        new(72, "3 days"),
        new(168, "1 week"),
    };

    public Task OnNavigatedToAsync()
    {
        Load();
        return Task.CompletedTask;
    }

    private void Load()
    {
        _loading = true;
        var s = _settings.Current;
        FolderRules.Clear();
        NameRules.Clear();
        foreach (var rule in s.ProtectedRules.Select(r => r.Clone()))
        {
            var vm = new ProtectedRuleViewModel(rule, this);
            (rule.Type == ProtectionRuleType.Folder ? FolderRules : NameRules).Add(vm);
        }
        NeverClean.Clear();
        foreach (var p in s.NeverClean) NeverClean.Add(p);

        DryRunMode = s.DryRunMode;
        UseRecycleBinForSystemCleanup = s.UseRecycleBinForSystemCleanup;
        UseRecycleBinForUserFiles = s.UseRecycleBinForUserFiles;
        MinTempFileAgeHours = s.MinTempFileAgeHours;
        HasPassword = s.HasPassword;
        ActiveRuleCount = _protection.ActiveRuleCount + NeverClean.Count;
        _loading = false;
    }

    internal void SaveRules()
    {
        if (_loading) return;
        var rules = FolderRules.Concat(NameRules).Select(r => r.Model.Clone()).ToList();
        _settings.Update(s => s.ProtectedRules = rules);
        ActiveRuleCount = _protection.ActiveRuleCount + NeverClean.Count;
        _messenger.Send(new ProtectionChangedMessage());
    }

    private void SaveNeverClean()
    {
        var list = NeverClean.ToList();
        _settings.Update(s => s.NeverClean = list);
        ActiveRuleCount = _protection.ActiveRuleCount + NeverClean.Count;
        _messenger.Send(new ProtectionChangedMessage());
    }

    partial void OnDryRunModeChanged(bool value)
    {
        if (_loading) return;
        _settings.Update(s => s.DryRunMode = value);
        _toasts.Show(value ? "Simulation mode on: cleaning will only report what it would remove." : "Simulation mode off.", NotificationKind.Info);
    }

    partial void OnUseRecycleBinForSystemCleanupChanged(bool value)
    {
        if (!_loading) _settings.Update(s => s.UseRecycleBinForSystemCleanup = value);
    }

    partial void OnUseRecycleBinForUserFilesChanged(bool value)
    {
        if (!_loading) _settings.Update(s => s.UseRecycleBinForUserFiles = value);
    }

    partial void OnMinTempFileAgeHoursChanged(int value)
    {
        if (!_loading) _settings.Update(s => s.MinTempFileAgeHours = value);
    }

    [RelayCommand]
    private void AddFolder()
    {
        var folder = _files.PickFolder("Choose a folder SpaceGuard should never touch");
        if (folder is null) return;
        if (FolderRules.Any(r => PathUtil.Normalize(r.Value).Equals(PathUtil.Normalize(folder), PathUtil.Comparison)))
        {
            _toasts.Show("That folder is already protected.");
            return;
        }
        FolderRules.Insert(0, new ProtectedRuleViewModel(new ProtectedRule { Value = folder, Type = ProtectionRuleType.Folder, Description = "Added by you" }, this));
        SaveRules();
        _toasts.Show("Folder protected.", NotificationKind.Success);
    }

    [RelayCommand]
    private async Task AddFolderNameAsync()
    {
        var name = await _dialogs.PromptTextAsync("Protect a folder name", "Any folder with this name will be skipped everywhere. Wildcards (*, ?) are allowed.", "e.g. node_modules or .terraform");
        if (string.IsNullOrWhiteSpace(name)) return;
        AddNameRule(name.Trim().Trim('\\', '/'), ProtectionRuleType.FolderName);
    }

    [RelayCommand]
    private async Task AddFilePatternAsync()
    {
        var pattern = await _dialogs.PromptTextAsync("Protect a file type", "Files matching this pattern will never be removed.", "e.g. *.pfx or secrets.json");
        if (string.IsNullOrWhiteSpace(pattern)) return;
        AddNameRule(pattern.Trim(), ProtectionRuleType.FilePattern);
    }

    private void AddNameRule(string value, ProtectionRuleType type)
    {
        if (value.IndexOfAny(new[] { '\\', '/', ':' }) >= 0)
        {
            _toasts.Show("Use just a name or pattern here — use \"Add folder\" for full paths.", NotificationKind.Warning);
            return;
        }
        if (NameRules.Any(r => r.Type == type && r.Value.Equals(value, StringComparison.OrdinalIgnoreCase)))
        {
            _toasts.Show("That rule already exists.");
            return;
        }
        NameRules.Insert(0, new ProtectedRuleViewModel(new ProtectedRule { Value = value, Type = type, Description = "Added by you" }, this));
        SaveRules();
        _toasts.Show($"\"{value}\" is now protected.", NotificationKind.Success);
    }

    [RelayCommand]
    private async Task RemoveRuleAsync(ProtectedRuleViewModel? rule)
    {
        if (rule is null) return;
        if (rule.IsDefault && !await _dialogs.AskAsync("Remove built-in protection?",
                $"\"{rule.DisplayValue}\" is a built-in protection ({rule.Description}). Without it, SpaceGuard may suggest removing files from this location.\n\nTip: you can switch the rule off instead, and turn it back on later.",
                "Remove rule", destructive: true))
            return;
        FolderRules.Remove(rule);
        NameRules.Remove(rule);
        SaveRules();
    }

    [RelayCommand]
    private async Task RestoreDefaultsAsync()
    {
        if (!await _dialogs.AskAsync("Restore default protection?", "All built-in rules are restored and switched on. Your own rules are kept.", "Restore")) return;
        var custom = FolderRules.Concat(NameRules).Where(r => !r.IsDefault).Select(r => r.Model.Clone()).ToList();
        var rules = DefaultProtectionRules.Create().Concat(custom).ToList();
        _settings.Update(s => s.ProtectedRules = rules);
        Load();
        _messenger.Send(new ProtectionChangedMessage());
        _toasts.Show("Default protection restored.", NotificationKind.Success);
    }

    [RelayCommand]
    private void AddNeverClean()
    {
        var folder = _files.PickFolder("Add a folder to the Never-Clean list");
        if (folder is null || NeverClean.Contains(folder, StringComparer.OrdinalIgnoreCase)) return;
        NeverClean.Add(folder);
        SaveNeverClean();
    }

    [RelayCommand]
    private void RemoveNeverClean(string? path)
    {
        if (path is null) return;
        NeverClean.Remove(path);
        SaveNeverClean();
    }

    [RelayCommand]
    private void BrowseTestPath()
    {
        var folder = _files.PickFolder("Pick a folder to test");
        if (folder is null) return;
        TestPath = folder;
        RunTest();
    }

    [RelayCommand]
    private void RunTest()
    {
        if (string.IsNullOrWhiteSpace(TestPath))
        {
            TestResult = null;
            TestIsProtected = null;
            return;
        }
        var isDir = Directory.Exists(TestPath);
        var match = _protection.Check(TestPath, isDir);
        TestIsProtected = match.IsProtected;
        TestResult = match.IsProtected
            ? $"Protected — {match.Reason}"
            : "Not protected. SpaceGuard would only remove items here if they show up in a scan and you select them.";
    }

    [RelayCommand]
    private async Task SetPasswordAsync()
    {
        var pwd = await _dialogs.PromptPasswordAsync(HasPassword ? "Change password" : "Lock cleaning with a password",
            "Anyone cleaning, deleting duplicates or large files will need this password.", isNewPassword: true);
        if (pwd is null) return;
        var (hash, salt) = _passwords.Hash(pwd);
        _settings.Update(s =>
        {
            s.PasswordHash = hash;
            s.PasswordSalt = salt;
            s.PasswordLockEnabled = true;
        });
        HasPassword = true;
        _toasts.Show("Cleaning is now password-protected.", NotificationKind.Success);
    }

    [RelayCommand]
    private async Task RemovePasswordAsync()
    {
        var pwd = await _dialogs.PromptPasswordAsync("Remove password", "Enter the current password to remove the lock.");
        if (pwd is null) return;
        var s = _settings.Current;
        if (!_passwords.Verify(pwd, s.PasswordHash, s.PasswordSalt))
        {
            _toasts.Show("Incorrect password.", NotificationKind.Error);
            return;
        }
        _settings.Update(x =>
        {
            x.PasswordHash = null;
            x.PasswordSalt = null;
            x.PasswordLockEnabled = false;
        });
        HasPassword = false;
        _toasts.Show("Password lock removed.", NotificationKind.Success);
    }
}
