using SpaceGuard.Core.Models;
using SpaceGuard.Core.Services.Cleaning;
using SpaceGuard.Core.Utilities;
using SpaceGuard.ViewModels.Abstractions;
using SpaceGuard.ViewModels.Dialogs;
using SpaceGuard.ViewModels.Infrastructure;

namespace SpaceGuard.Core.Tests;

/// <summary>Records dialogs and answers them with fixed values.</summary>
internal sealed class FakeDialogs : IDialogService
{
    public bool Answer { get; set; } = true;
    public List<ConfirmationRequest> Confirmations { get; } = new();
    public List<string> Asked { get; } = new();
    public List<string> Messages { get; } = new();

    public Task<bool> ConfirmAsync(ConfirmationRequest request)
    {
        Confirmations.Add(request);
        return Task.FromResult(Answer);
    }

    public Task ShowMessageAsync(string title, string message, MessageKind kind = MessageKind.Info, string? details = null)
    {
        Messages.Add($"{title}: {message}");
        return Task.CompletedTask;
    }

    public Task<bool> AskAsync(string title, string message, string confirmText = "Continue", string cancelText = "Cancel", bool destructive = false)
    {
        Asked.Add(title);
        return Task.FromResult(Answer);
    }

    public List<DialogViewModelBase> Dialogs { get; } = new();

    /// <summary>Called with each custom dialog before it is answered (e.g. to untick items).</summary>
    public Action<DialogViewModelBase>? OnDialog { get; set; }

    public Task<bool> ShowDialogAsync(DialogViewModelBase dialog)
    {
        Dialogs.Add(dialog);
        OnDialog?.Invoke(dialog);
        return Task.FromResult(Answer);
    }

    public Task<string?> PromptPasswordAsync(string title, string message, bool isNewPassword = false) => Task.FromResult<string?>(null);
    public Task<string?> PromptTextAsync(string title, string prompt, string placeholder = "", string? initial = null) => Task.FromResult(initial);
}

internal sealed class FakeToasts : IToastService
{
    public List<(string Message, NotificationKind Kind)> Shown { get; } = new();
    public void Show(string message, NotificationKind kind = NotificationKind.Info) => Shown.Add((message, kind));
}

internal sealed class FakeShell : IAppShell
{
    public bool IsElevated { get; set; }
    public bool IsWindowVisible { get; set; } = true;
    public int Restarts { get; private set; }
    public void ShowMainWindow() { }
    public void RestartElevated() => Restarts++;
    public void Exit() { }
}

internal sealed class AllowGuard : ICleaningGuard
{
    public Task<bool> AuthorizeAsync() => Task.FromResult(true);
    public string DescribeMode(DeleteMode mode, bool dryRun) => "test";
}

internal sealed class FakeActions : ISystemActionService
{
    public List<string> Opened { get; } = new();
    public Task<ProcessResult> DeleteDriverPackageAsync(string oemInf, CancellationToken ct) => Task.FromResult(new ProcessResult(0, "", ""));
    public Task<ProcessResult> DisableHibernationAsync(CancellationToken ct) => Task.FromResult(new ProcessResult(0, "", ""));
    public Task<(int Deleted, string? Error)> DeleteOldRestorePointsAsync(CancellationToken ct) => Task.FromResult((0, (string?)null));
    public void OpenInExplorer(string path) => Opened.Add(path);
    public void OpenUri(string uri) => Opened.Add(uri);
    public void LaunchDiskCleanup() { }
}
