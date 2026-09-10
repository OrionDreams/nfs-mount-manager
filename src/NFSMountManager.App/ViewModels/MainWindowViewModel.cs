using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NFSMountManager.Application;
using NFSMountManager.Domain;
using NFSMountManager.App.Services;

namespace NFSMountManager.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly IMountDiscoveryService discovery;
    private readonly ISettingsService settingsService;
    private readonly IIdentityService identity;
    private readonly IPrivilegedHelperClient helper;
    private readonly IMountPlanBuilder planBuilder;
    private readonly IConfirmationService confirmation;
    private readonly IDolphinPlacesService dolphinPlaces;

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
    private bool hasErrorMessage;

    [ObservableProperty]
    private bool isBusy;

    public MainWindowViewModel(
        IMountDiscoveryService discovery,
        ISettingsService settingsService,
        IIdentityService identity,
        IPrivilegedHelperClient helper,
        IMountPlanBuilder planBuilder,
        IConfirmationService confirmation,
        IDolphinPlacesService dolphinPlaces)
    {
        this.discovery = discovery;
        this.settingsService = settingsService;
        this.identity = identity;
        this.helper = helper;
        this.planBuilder = planBuilder;
        this.confirmation = confirmation;
        this.dolphinPlaces = dolphinPlaces;
        _ = InitializeAsync();
    }

    partial void OnRemoteChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(ShareName)) ShareName = MountValidation.DeriveShareName(value);
    }

    partial void OnErrorMessageChanged(string value) => HasErrorMessage = !string.IsNullOrWhiteSpace(value);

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
            var plan = await planBuilder.BuildAsync(request);
            var stagingDirectory = await StagePlanAsync(plan);
            var response = await helper.ExecuteAsync(
                new HelperRequest(HelperOperations.Create, request, StagingDirectory: stagingDirectory));
            if (!response.Success)
            {
                Status = "Mount creation failed.";
                ErrorMessage = $"{response.Message}{Environment.NewLine}Generated unit files remain at '{stagingDirectory}'.";
                return;
            }

            Status = response.Message;
            await RefreshCoreAsync();
        });
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task RebuildAsync(DiscoveredMount mount)
    {
        ArgumentNullException.ThrowIfNull(mount);

        await ExecuteAsync(async () =>
        {
            if (!mount.CanRebuild)
            {
                Status = "Only complete NFS mounts with discoverable configuration can be rebuilt.";
                return;
            }

            var request = CreateRebuildRequest(mount);
            var errors = MountValidation.Validate(request);
            if (errors.Count != 0)
            {
                Status = string.Join(" ", errors);
                return;
            }

            var confirmed = await confirmation.ConfirmAsync(
                $"Rebuild {mount.DisplayName}?",
                $"This will regenerate all systemd unit files for {mount.VisiblePath} "
                + "and restart its automounts. The remote files will not be changed.",
                "Delete and Rebuild");
            if (!confirmed)
            {
                Status = "Rebuild canceled.";
                return;
            }

            var plan = await planBuilder.BuildAsync(request);
            var stagingDirectory = await StagePlanAsync(plan);
            var response = await helper.ExecuteAsync(
                new HelperRequest(
                    HelperOperations.Rebuild,
                    request,
                    StagingDirectory: stagingDirectory,
                    UnitNames: mount.ManagedUnitFiles));
            if (!response.Success)
            {
                Status = "Mount rebuild failed.";
                ErrorMessage = $"{response.Message}{Environment.NewLine}Generated unit files remain at '{stagingDirectory}'.";
                return;
            }

            await RefreshCoreAsync();
            Status = response.Message;
        });
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task RestartAsync(DiscoveredMount mount) => ExecuteUnitActionAsync(HelperOperations.Restart, mount);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task StopAsync(DiscoveredMount mount) => ExecuteUnitActionAsync(HelperOperations.Stop, mount);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task EnableAsync(DiscoveredMount mount) => ExecuteUnitActionAsync(HelperOperations.Enable, mount);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task DisableAsync(DiscoveredMount mount) => ExecuteUnitActionAsync(HelperOperations.Disable, mount);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task AddToDolphinPlacesAsync(DiscoveredMount mount)
    {
        ArgumentNullException.ThrowIfNull(mount);

        await ExecuteAsync(async () =>
        {
            var result = await dolphinPlaces.AddAsync(mount.VisiblePath, mount.DisplayName);
            Status = result.Added
                ? $"Added {mount.DisplayName} to Dolphin Places."
                : $"{mount.DisplayName} is already in Dolphin Places.";
        });
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task DeleteAsync(DiscoveredMount mount)
    {
        ArgumentNullException.ThrowIfNull(mount);

        await ExecuteAsync(async () =>
        {
            if (!mount.CanDelete) return;

            var confirmed = await confirmation.ConfirmAsync(
                $"Delete {mount.DisplayName}?",
                $"This will stop and remove the managed systemd units for {mount.VisiblePath}. "
                + "The mount directories and remote files will not be deleted.");
            if (!confirmed)
            {
                Status = "Delete canceled.";
                return;
            }

            var archiveDirectory = CreateDeleteArchiveDirectory();
            var response = await helper.ExecuteAsync(new HelperRequest(
                HelperOperations.Delete,
                UnitNames: GetDeleteUnits(mount),
                ArchiveDirectory: archiveDirectory));
            if (!response.Success)
            {
                Status = "Mount deletion failed.";
                ErrorMessage = response.Message;
                return;
            }

            await RefreshCoreAsync();
            Status = $"Delete completed. Unit files archived at '{archiveDirectory}'.";
        });
    }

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
            var response = await helper.ExecuteAsync(new HelperRequest(operation, UnitNames: units));
            if (!response.Success)
            {
                Status = "Mount action failed.";
                ErrorMessage = response.Message;
                return;
            }

            await RefreshCoreAsync();
            Status = operation == HelperOperations.Restart
                ? $"{response.Message} If an open directory view is empty, press F5 to refresh it."
                : response.Message;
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

        if (operation == HelperOperations.Restart)
        {
            var automounts = new[] { mount.RawAutomountUnit, mount.AutomountUnit ?? mount.MountUnit };
            return automounts.OfType<string>().ToArray();
        }

        if (operation == HelperOperations.Stop)
        {
            var units = new[]
            {
                mount.AutomountUnit ?? mount.MountUnit,
                mount.MountUnit,
                mount.RawAutomountUnit,
                mount.RawMountUnit
            };
            return units.OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        }

        return [mount.AutomountUnit ?? mount.MountUnit];
    }

    private static CreateMountRequest CreateRebuildRequest(DiscoveredMount mount)
    {
        var visiblePath = NormalizeMountPath(mount.VisiblePath, "visible");
        var visibleRoot = Path.GetDirectoryName(visiblePath);
        var shareName = Path.GetFileName(visiblePath);
        if (string.IsNullOrWhiteSpace(visibleRoot) || string.IsNullOrWhiteSpace(shareName))
            throw new InvalidOperationException("Unable to determine the visible mount layout.");
        if (string.IsNullOrWhiteSpace(mount.Remote))
            throw new InvalidOperationException("Unable to determine the remote NFS directory.");

        var rawRoot = "/mnt/.raw";
        if (mount.UsesBindFs)
        {
            if (string.IsNullOrWhiteSpace(mount.RawPath) || mount.Mapping is null)
                throw new InvalidOperationException("Unable to determine the existing bindfs configuration.");

            var rawPath = NormalizeMountPath(mount.RawPath, "raw");
            rawRoot = Path.GetDirectoryName(rawPath)
                ?? throw new InvalidOperationException("Unable to determine the raw mount layout.");
        }

        return new CreateMountRequest(
            mount.Remote,
            shareName,
            mount.UsesBindFs ? MountMode.BindFsMapping : MountMode.ExactServerIdentity,
            new AppSettings(rawRoot, visibleRoot, mount.TimeoutIdleSeconds),
            mount.UsesBindFs ? mount.Mapping : null,
            OverwriteExisting: true);
    }

    private static string NormalizeMountPath(string path, string label)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new InvalidOperationException($"Unable to determine the {label} mount path.");

        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationException($"The existing {label} mount path is invalid.", ex);
        }
    }

    private static IReadOnlyList<string> GetDeleteUnits(DiscoveredMount mount)
    {
        var units = new[]
        {
            mount.AutomountUnit ?? mount.MountUnit,
            mount.MountUnit,
            mount.RawAutomountUnit,
            mount.RawMountUnit
        };
        return units.OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
    }

    private static string CreateDeleteArchiveDirectory()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home) || !Path.IsPathFullyQualified(home))
            throw new InvalidOperationException("Unable to determine the current user's home directory.");

        return Path.Combine(
            home,
            ".nfs-mount-manager",
            "deleted",
            $"{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}");
    }

    private static async Task<string> StagePlanAsync(MountPlan plan, CancellationToken ct = default)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home) || !Path.IsPathFullyQualified(home))
            throw new InvalidOperationException("Unable to determine the current user's home directory.");

        var root = Path.Combine(home, ".nfs-mount-manager");
        var rootInfo = new DirectoryInfo(root);
        if (rootInfo.Exists && rootInfo.LinkTarget is not null)
            throw new IOException($"Refusing to use symlinked staging directory '{root}'.");

        rootInfo.Create();
        SetPrivateUnixMode(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var stagingDirectory = Path.Combine(root, $"units-{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDirectory);
        SetPrivateUnixMode(stagingDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        foreach (var unit in plan.Units)
        {
            if (!string.Equals(Path.GetFileName(unit.Name), unit.Name, StringComparison.Ordinal))
                throw new InvalidOperationException($"Generated unit name '{unit.Name}' is not a file name.");

            var path = Path.Combine(stagingDirectory, unit.Name);
            await File.WriteAllTextAsync(path, unit.Content, ct);
            SetPrivateUnixMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        return stagingDirectory;
    }

    private static void SetPrivateUnixMode(string path, UnixFileMode mode)
    {
        if (OperatingSystem.IsLinux()) File.SetUnixFileMode(path, mode);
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
