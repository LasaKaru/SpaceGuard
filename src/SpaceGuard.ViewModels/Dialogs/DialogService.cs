using CommunityToolkit.Mvvm.ComponentModel;

namespace SpaceGuard.ViewModels.Dialogs;

public interface IDialogService
{
    Task<bool> ConfirmAsync(ConfirmationRequest request);
    Task ShowMessageAsync(string title, string message, MessageKind kind = MessageKind.Info, string? details = null);
    Task<bool> AskAsync(string title, string message, string confirmText = "Continue", string cancelText = "Cancel", bool destructive = false);
    /// <summary>Returns null if cancelled.</summary>
    Task<string?> PromptPasswordAsync(string title, string message, bool isNewPassword = false);
    Task<string?> PromptTextAsync(string title, string prompt, string placeholder = "", string? initial = null);
    /// <summary>Shows any dialog view model; true when it completed with its main action.</summary>
    Task<bool> ShowDialogAsync(DialogViewModelBase dialog);
}

/// <summary>Hosts one in-window modal dialog at a time (the view renders <see cref="Current"/>).</summary>
public sealed partial class DialogHostViewModel : ObservableObject, IDialogService
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    [ObservableProperty]
    private DialogViewModelBase? _current;

    public bool IsOpen => Current is not null;

    partial void OnCurrentChanged(DialogViewModelBase? value) => OnPropertyChanged(nameof(IsOpen));

    private async Task<bool> ShowAsync(DialogViewModelBase dialog)
    {
        await _gate.WaitAsync();
        try
        {
            Current = dialog;
            return await dialog.Completion;
        }
        finally
        {
            Current = null;
            _gate.Release();
        }
    }

    public Task<bool> ShowDialogAsync(DialogViewModelBase dialog) => ShowAsync(dialog);

    public Task<bool> ConfirmAsync(ConfirmationRequest request) => ShowAsync(new ConfirmDialogViewModel(request));

    public Task ShowMessageAsync(string title, string message, MessageKind kind = MessageKind.Info, string? details = null) =>
        ShowAsync(new MessageDialogViewModel(title, message, kind, details));

    public Task<bool> AskAsync(string title, string message, string confirmText = "Continue", string cancelText = "Cancel", bool destructive = false) =>
        ShowAsync(new ConfirmDialogViewModel(new ConfirmationRequest
        {
            Title = title,
            Message = message,
            ConfirmText = confirmText,
            CancelText = cancelText,
            IsDestructive = destructive,
        }));

    public async Task<string?> PromptPasswordAsync(string title, string message, bool isNewPassword = false)
    {
        var vm = new PasswordDialogViewModel(title, message, isNewPassword);
        return await ShowAsync(vm) ? vm.Password : null;
    }

    public async Task<string?> PromptTextAsync(string title, string prompt, string placeholder = "", string? initial = null)
    {
        var vm = new TextInputDialogViewModel(title, prompt, placeholder, initial);
        return await ShowAsync(vm) ? vm.Text.Trim() : null;
    }
}
