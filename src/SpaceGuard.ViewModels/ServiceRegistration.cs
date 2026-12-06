using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using SpaceGuard.ViewModels.Dialogs;
using SpaceGuard.ViewModels.Infrastructure;
using SpaceGuard.ViewModels.Pages;

namespace SpaceGuard.ViewModels;

public static class ServiceRegistration
{
    /// <summary>Registers view models and UI-agnostic presentation services.</summary>
    public static IServiceCollection AddSpaceGuardViewModels(this IServiceCollection services)
    {
        services.AddSingleton<IMessenger>(WeakReferenceMessenger.Default);
        services.AddSingleton<DialogHostViewModel>();
        services.AddSingleton<IDialogService>(sp => sp.GetRequiredService<DialogHostViewModel>());
        services.AddSingleton<ToastService>();
        services.AddSingleton<IToastService>(sp => sp.GetRequiredService<ToastService>());
        services.AddSingleton<ICleaningGuard, CleaningGuard>();
        services.AddSingleton<IWelcomeTour, WelcomeTour>();
        services.AddSingleton<UpdatesViewModel>();
        services.AddSingleton<BackgroundMonitor>();

        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<SmartCleanViewModel>();
        services.AddSingleton<DuplicatesViewModel>();
        services.AddSingleton<LargeFilesViewModel>();
        services.AddSingleton<SpaceMapViewModel>();
        services.AddSingleton<AppsViewModel>();
        services.AddSingleton<OptimizeViewModel>();
        services.AddSingleton<RegistryViewModel>();
        services.AddSingleton<SafetyViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainViewModel>();
        return services;
    }
}
