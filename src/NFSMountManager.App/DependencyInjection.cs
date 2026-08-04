using Microsoft.Extensions.DependencyInjection;
using NFSMountManager.App.Services;
using NFSMountManager.App.ViewModels;
using NFSMountManager.Application;
using NFSMountManager.Infrastructure;

namespace NFSMountManager.App;

internal static class DependencyInjection
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<ISystemdEscaper, SystemdEscaper>();
        services.AddSingleton<IMountPlanBuilder, MountPlanBuilder>();
        services.AddSingleton<IMountDiscoveryService, MountDiscoveryService>();
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<IIdentityService, IdentityService>();
        services.AddSingleton<IPrivilegedHelperClient, PrivilegedHelperClient>();
        services.AddSingleton<IDolphinPlacesService, DolphinPlacesService>();
        services.AddSingleton<IConfirmationService, ConfirmationService>();
        services.AddSingleton<MainWindowViewModel>();
        return services;
    }
}
