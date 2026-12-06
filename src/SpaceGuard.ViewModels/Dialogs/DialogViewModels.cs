using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceGuard.Core.Models;

namespace SpaceGuard.ViewModels.Dialogs;

public abstract partial class DialogViewModelBase : ObservableObject
{
    private readonly TaskCompletionSource<bool> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<bool> Completion => _tcs.Task;

    protected void Complete(bool result) => _tcs.TrySetResult(result);

    /// <summary>Esc / backdrop click.</summary>
    [RelayCommand]
    public virtual void Cancel() => Complete(false);
}

public sealed partial class ConfirmDialogViewModel : DialogViewModelBase
{
    public ConfirmDialogViewModel(ConfirmationRequest request) => Request = request;

    public ConfirmationRequest Request { get; }
    public string Title => Request.Title;
    public string Message => Request.Message;
    public IReadOnlyList<ConfirmationLine> Lines => Request.Lines;
    public long TotalBytes => Request.TotalBytes;
    public int TotalItems => Request.TotalItems;
    public IReadOnlyList<string> Warnings => Request.Warnings;
    public bool HasWarnings => Request.Warnings.Count > 0;
    public bool HasLines => Request.Lines.Count > 0;
    public bool RequireAcknowledgement => Request.RequireAcknowledgement;
    public bool IsDryRun => Request.IsDryRun;
    public bool HasAdvanced => Request.Lines.Any(l => l.Risk == RiskLevel.Advanced);
    public string? ModeDescription => Request.ModeDescription;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private bool _acknowledged;

    private bool CanConfirm() => !RequireAcknowledgement || Acknowledged;

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm() => Complete(true);
}

public sealed partial class MessageDialogViewModel : DialogViewModelBase
{
    public MessageDialogViewModel(string title, string message, MessageKind kind, string? details = null)
    {
        Title = title;
        Message = message;
        Kind = kind;
        Details = details;
    }

    public string Title { get; }
    public string Message { get; }
    public string? Details { get; }
    public bool HasDetails => !string.IsNullOrWhiteSpace(Details);
    public MessageKind Kind { get; }

    [RelayCommand]
    private void Ok() => Complete(true);
}

public sealed partial class PasswordDialogViewModel : DialogViewModelBase
{
    public PasswordDialogViewModel(string title, string message, bool isNewPassword)
    {
        Title = title;
        Message = message;
        IsNewPassword = isNewPassword;
    }

    public string Title { get; }
    public string Message { get; }
    public bool IsNewPassword { get; }

    /// <summary>Set from the view's PasswordBox (PasswordBox.Password is not bindable by design).</summary>
    public string Password { get; set; } = string.Empty;
    public string ConfirmPassword { get; set; } = string.Empty;

    [ObservableProperty]
    private string? _error;

    [RelayCommand]
    private void Ok()
    {
        if (string.IsNullOrEmpty(Password))
        {
            Error = "Enter a password.";
            return;
        }
        if (IsNewPassword)
        {
            if (Password.Length < 4) { Error = "Use at least 4 characters."; return; }
            if (Password != ConfirmPassword) { Error = "The passwords don't match."; return; }
        }
        Complete(true);
    }
}

public sealed partial class TextInputDialogViewModel : DialogViewModelBase
{
    public TextInputDialogViewModel(string title, string prompt, string placeholder, string? initial)
    {
        Title = title;
        Prompt = prompt;
        Placeholder = placeholder;
        _text = initial ?? string.Empty;
    }

    public string Title { get; }
    public string Prompt { get; }
    public string Placeholder { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OkCommand))]
    private string _text;

    private bool CanOk() => !string.IsNullOrWhiteSpace(Text);

    [RelayCommand(CanExecute = nameof(CanOk))]
    private void Ok() => Complete(true);
}
