using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceGuard.ViewModels.Abstractions;

namespace SpaceGuard.ViewModels.Infrastructure;

public interface IToastService
{
    void Show(string message, NotificationKind kind = NotificationKind.Info);
}

public sealed partial class ToastViewModel : ObservableObject
{
    private readonly ToastService _owner;

    public ToastViewModel(ToastService owner, string message, NotificationKind kind)
    {
        _owner = owner;
        Message = message;
        Kind = kind;
    }

    public string Message { get; }
    public NotificationKind Kind { get; }

    [ObservableProperty]
    private bool _isClosing;

    [RelayCommand]
    private void Close() => _owner.Dismiss(this);
}

/// <summary>In-app toasts (bottom-right). Must be used from the UI thread.</summary>
public sealed class ToastService : IToastService
{
    public ObservableCollection<ToastViewModel> Toasts { get; } = new();

    public void Show(string message, NotificationKind kind = NotificationKind.Info)
    {
        var toast = new ToastViewModel(this, message, kind);
        Toasts.Add(toast);
        while (Toasts.Count > 4) Toasts.RemoveAt(0);
        _ = AutoDismissAsync(toast);
    }

    private async Task AutoDismissAsync(ToastViewModel toast)
    {
        await Task.Delay(TimeSpan.FromSeconds(toast.Kind == NotificationKind.Error ? 7 : 4));
        Dismiss(toast);
    }

    internal async void Dismiss(ToastViewModel toast)
    {
        if (!Toasts.Contains(toast) || toast.IsClosing) return;
        toast.IsClosing = true;
        await Task.Delay(250);
        Toasts.Remove(toast);
    }
}
