using System.Collections.ObjectModel; using CommunityToolkit.Mvvm.ComponentModel; using CommunityToolkit.Mvvm.Input; using NFSMountManager.Application; using NFSMountManager.Domain; using NFSMountManager.Infrastructure;
namespace NFSMountManager.App.ViewModels;
public partial class MainWindowViewModel:ObservableObject
{
 private readonly IMountDiscoveryService discovery; private readonly ISettingsService settingsService; private readonly IIdentityService identity; private readonly IPrivilegedHelperClient helper;
 public ObservableCollection<DiscoveredMount> Mounts{get;}=[];
 [ObservableProperty] private string remote=""; [ObservableProperty] private string shareName=""; [ObservableProperty] private bool useBindFs=true;
 [ObservableProperty] private uint localUid; [ObservableProperty] private uint localGid; [ObservableProperty] private uint remoteUid; [ObservableProperty] private uint remoteGid;
 [ObservableProperty] private string rawMountRoot="/mnt/.raw"; [ObservableProperty] private string visibleMountRoot="/mnt"; [ObservableProperty] private int timeoutIdleSeconds=300;
 [ObservableProperty] private string status="Ready"; [ObservableProperty] private string remoteIdentityWarning="";
 public MainWindowViewModel(IMountDiscoveryService d,ISettingsService s,IIdentityService i,IPrivilegedHelperClient h){discovery=d;settingsService=s;identity=i;helper=h;_=InitializeAsync();}
 partial void OnRemoteChanged(string value){if(string.IsNullOrWhiteSpace(ShareName))ShareName=MountValidation.DeriveShareName(value);}
 [RelayCommand] private async Task InitializeAsync(){var s=await settingsService.LoadAsync();RawMountRoot=s.RawMountRoot;VisibleMountRoot=s.VisibleMountRoot;TimeoutIdleSeconds=s.TimeoutIdleSeconds;var x=await identity.GetCurrentIdentityAsync();LocalUid=x.Uid;LocalGid=x.Gid;await RefreshAsync();}
 [RelayCommand] private async Task RefreshAsync(){Mounts.Clear();foreach(var m in await discovery.DiscoverAsync())Mounts.Add(m);Status=$"Loaded {Mounts.Count} mount entries.";}
 [RelayCommand] private async Task DetectRemoteIdentityAsync(){var x=await identity.SuggestRemoteIdentityAsync(Remote);if(x is null){RemoteIdentityWarning="No existing matching mount was found.";return;}RemoteUid=x.Uid;RemoteGid=x.Gid;RemoteIdentityWarning=x.Warning;}
 [RelayCommand] private async Task AddMountAsync(){var req=new CreateMountRequest(Remote,ShareName,UseBindFs?MountMode.BindFsMapping:MountMode.ExactServerIdentity,new(RawMountRoot,VisibleMountRoot,TimeoutIdleSeconds),UseBindFs?new(LocalUid,LocalGid,RemoteUid,RemoteGid):null);var errors=MountValidation.Validate(req);if(errors.Count>0){Status=string.Join(" ",errors);return;}await settingsService.SaveAsync(req.Settings);var r=await helper.ExecuteAsync(new("create",req));Status=r.Message;if(r.Success)await RefreshAsync();}
 [RelayCommand] private async Task StartAsync(DiscoveredMount m)=>await Act("start",m.AutomountUnit??m.MountUnit);
 [RelayCommand] private async Task StopAsync(DiscoveredMount m)=>await Act("stop",m.AutomountUnit??m.MountUnit);
 [RelayCommand] private async Task EnableAsync(DiscoveredMount m)=>await Act("enable",m.AutomountUnit??m.MountUnit);
 [RelayCommand] private async Task DisableAsync(DiscoveredMount m)=>await Act("disable",m.AutomountUnit??m.MountUnit);
 private async Task Act(string op,string unit){var r=await helper.ExecuteAsync(new(op,UnitName:unit));Status=r.Message;await RefreshAsync();}
}
