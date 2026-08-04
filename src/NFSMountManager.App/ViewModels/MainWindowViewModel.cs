using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NFSMountManager.Application;
using NFSMountManager.Domain;

namespace NFSMountManager.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly IMountDiscoveryService discovery;
    private readonly ISettingsService settingsService;
    private readonly IIdentityService identity;
    private readonly IPrivilegedHelperClient helper;

    public ObservableCollection<DiscoveredMount> Mounts { get; } = [];

    [ObservableProperty]
    private string remote = string.Empty;

    [ObservableProperty]
    private string shareName = string.Empty;

    [ObservableProperty]
    private bool useBindFs = true;

    [ObservableProperty]
    private uint localUid;

    [ObservableProperty]
    private uint localGid;

    [ObservableProperty]
    private uint remoteUid;

    [ObservableProperty]
    private uint remoteGid;

    [ObservableProperty]
    private string rawMountRoot = "/mnt/.raw";

    [ObservableProperty]
    private string visibleMountRoot = "/mnt";

    [ObservableProperty]
    private int timeoutIdleSeconds = 300;

    [ObservableProperty]
    private string status = "Ready";

    [ObservableProperty]
    private string remoteIdentityWarning = string.Empty;

    [ObservableProperty]
    private string errorMessage = string.Empty;

    [ObservableProperty]
    private bool isBusy;

    public MainWindowViewModel(
        IMountDiscoveryService discovery,
        ISettingsService settingsService,
        IIdentityService identity,
        IPrivilegedHelperClient helper)
    {
        this.discovery = discovery;
        this.settingsService = settingsService;
        this.identity = identity;
        this.helper = helper;
        _ = InitializeAsync();
    }

    partial void OnRemoteChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(ShareName)) ShareName = MountValidation.DeriveShareName(value);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task RefreshAsync()
    {
        await ExecuteAsync(RefreshCoreAsync);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task DetectRemoteIdentityAsync()
    {
        await ExecuteAsync(async () =>
        {
            var result = await identity.SuggestRemoteIdentityAsync(Remote);
            if (result is null)
            {
                RemoteIdentityWarning = "No existing matching mount was found.";
                return;
            }

            RemoteUid = result.Uid;
            RemoteGid = result.Gid;
            RemoteIdentityWarning = result.Warning;
        });
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task AddMountAsync()
    {
        var request = new CreateMountRequest(
            Remote,
            ShareName,
            UseBindFs ? MountMode.BindFsMapping : MountMode.ExactServerIdentity,
            new AppSettings(RawMountRoot, VisibleMountRoot, TimeoutIdleSeconds),
            UseBindFs ? new IdentityMapping(LocalUid, LocalGid, RemoteUid, RemoteGid) : null);
        var errors = MountValidation.Validate(request);
        if (errors.Count != 0)
        {
            Status = string.Join(" ", errors);
            ErrorMessage = string.Empty;
            return;
        }

        await ExecuteAsync(async () =>
        {
            await settingsService.SaveAsync(request.Settings);
            var response = await helper.ExecuteAsync(new HelperRequest(HelperOperations.Create, request));
            Status = response.Message;
            if (response.Success) await RefreshCoreAsync();
        });
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task StartAsync(DiscoveredMount mount) => ExecuteUnitActionAsync(HelperOperations.Start, mount);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task StopAsync(DiscoveredMount mount) => ExecuteUnitActionAsync(HelperOperations.Stop, mount);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task EnableAsync(DiscoveredMount mount) => ExecuteUnitActionAsync(HelperOperations.Enable, mount);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task DisableAsync(DiscoveredMount mount) => ExecuteUnitActionAsync(HelperOperations.Disable, mount);

    private async Task InitializeAsync()
    {
        await ExecuteAsync(async () =>
        {
            var settings = await settingsService.LoadAsync();
            RawMountRoot = settings.RawMountRoot;
            VisibleMountRoot = settings.VisibleMountRoot;
            TimeoutIdleSeconds = settings.TimeoutIdleSeconds;

            var currentIdentity = await identity.GetCurrentIdentityAsync();
            LocalUid = currentIdentity.Uid;
            LocalGid = currentIdentity.Gid;
            await RefreshCoreAsync();
        });
    }

    private async Task RefreshCoreAsync()
    {
        var mounts = await discovery.DiscoverAsync();
        await UpdateMountsOnUiThreadAsync(mounts);
        Status = $"Loaded {Mounts.Count} mount entries.";
    }

    private async Task ExecuteUnitActionAsync(string operation, DiscoveredMount mount)
    {
        ArgumentNullException.ThrowIfNull(mount);
        var units = GetActionUnits(operation, mount);
        if (units.Count == 0) return;

        await ExecuteAsync(async () =>
        {
            foreach (var unit in units)
            {
                var response = await helper.ExecuteAsync(new HelperRequest(operation, UnitName: unit));
                Status = response.Message;
                if (!response.Success) return;
            }

            await RefreshCoreAsync();
        });
    }

    private static IReadOnlyList<string> GetActionUnits(string operation, DiscoveredMount mount)
    {
        if (operation is HelperOperations.Enable or HelperOperations.Disable)
        {
            var automounts = operation == HelperOperations.Enable
                ? new[] { mount.RawAutomountUnit, mount.AutomountUnit }
                : new[] { mount.AutomountUnit, mount.RawAutomountUnit };
            return automounts.OfType<string>().ToArray();
        }

        return [mount.AutomountUnit ?? mount.MountUnit];
    }

    private async Task ExecuteAsync(Func<Task> operation)
    {
        if (IsBusy) return;

        IsBusy = true;
        ErrorMessage = string.Empty;
        try
        {
            await operation();
        }
        catch (OperationCanceledException)
        {
            Status = "Operation canceled.";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            Status = "Operation failed.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task UpdateMountsOnUiThreadAsync(IReadOnlyList<DiscoveredMount> mounts)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            ReplaceMounts(mounts);
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(() => ReplaceMounts(mounts));
    }

    private void ReplaceMounts(IReadOnlyList<DiscoveredMount> mounts)
    {
        Mounts.Clear();
        foreach (var mount in mounts) Mounts.Add(mount);
    }
}
