using AvaloniaApplication = Avalonia.Application; 
using Avalonia.Controls.ApplicationLifetimes; 
using Avalonia.Markup.Xaml; 
using Microsoft.Extensions.DependencyInjection; 
using NFSMountManager.Application; 
using NFSMountManager.Infrastructure; 
using NFSMountManager.App.ViewModels; 
using NFSMountManager.App.Views;


namespace NFSMountManager.App;

public sealed partial class App:AvaloniaApplication
{
 public override void Initialize()=>AvaloniaXamlLoader.Load(this);
 public override void OnFrameworkInitializationCompleted(){
  var services=new ServiceCollection(); services.AddSingleton<IProcessRunner,ProcessRunner>(); services.AddSingleton<ISystemdEscaper,SystemdEscaper>(); services.AddSingleton<IMountPlanBuilder,MountPlanBuilder>(); services.AddSingleton<IMountDiscoveryService,MountDiscoveryService>(); services.AddSingleton<ISettingsService,SettingsService>(); services.AddSingleton<IIdentityService,IdentityService>(); services.AddSingleton<IPrivilegedHelperClient,PrivilegedHelperClient>(); services.AddSingleton<MainWindowViewModel>();
  var provider=services.BuildServiceProvider(); if(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)d.MainWindow=new MainWindow{DataContext=provider.GetRequiredService<MainWindowViewModel>()}; base.OnFrameworkInitializationCompleted();
 }
}
