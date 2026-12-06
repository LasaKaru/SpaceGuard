using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Security;
using SpaceGuard.Core.Services.Settings;
using SpaceGuard.Core.Utilities;
using SpaceGuard.ViewModels.Abstractions;
using SpaceGuard.ViewModels.Dialogs;

namespace SpaceGuard.ViewModels.Infrastructure;

public interface ICleaningGuard
{
    /// <summary>Asks for the cleaning password when the lock is enabled.</summary>
    Task<bool> AuthorizeAsync();

    /// <summary>Human-readable explanation of what happens to removed files.</summary>
    string DescribeMode(DeleteMode mode, bool dryRun);
}

public sealed class CleaningGuard : ICleaningGuard
{
    private readonly ISettingsService _settings;
    private readonly IPasswordService _passwords;
    private readonly IDialogService _dialogs;
    private readonly IToastService _toasts;

    public CleaningGuard(ISettingsService settings, IPasswordService passwords, IDialogService dialogs, IToastService toasts)
    {
        _settings = settings;
        _passwords = passwords;
        _dialogs = dialogs;
        _toasts = toasts;
    }

    public async Task<bool> AuthorizeAsync()
    {
        var s = _settings.Current;
        if (!s.HasPassword) return true;
        var password = await _dialogs.PromptPasswordAsync("Cleaning is locked", "Enter your SpaceGuard password to continue.");
        if (password is null) return false;
        if (_passwords.Verify(password, s.PasswordHash, s.PasswordSalt)) return true;
        _toasts.Show("Incorrect password. Nothing was removed.", NotificationKind.Error);
        return false;
    }

    public string DescribeMode(DeleteMode mode, bool dryRun)
    {
        if (dryRun) return "Simulation mode is on: nothing will actually be deleted.";
        return mode switch
        {
            DeleteMode.RecycleBin => "Files will be moved to the Recycle Bin, so you can restore them.",
            DeleteMode.MoveToFolder => $"Files will be moved to your review folder ({PathUtil.Compact(_settings.Current.DuplicateReviewFolder, 60)}).",
            _ => "Files will be permanently deleted.",
        };
    }
}
