namespace NFSMountManager.Domain;

public sealed record AppSettings(string RawMountRoot = "/mnt/.raw", string VisibleMountRoot = "/mnt", int TimeoutIdleSeconds = 300);

public sealed record IdentityMapping(uint LocalUid, uint LocalGid, uint RemoteUid, uint RemoteGid);

public enum MountMode { BindFsMapping, ExactServerIdentity }

public enum MountStatus
{
    NotCreated,
    Created,
    Enabled,
    Running
}

public sealed record CreateMountRequest(
    string Remote,
    string ShareName,
    MountMode Mode,
    AppSettings Settings,
    IdentityMapping? Mapping,
    bool OverwriteExisting = false);

public sealed record UnitState(string Name, string ActiveState, string SubState, string UnitFileState)
{
    public bool IsActive => ActiveState == "active";
    public bool IsEnabled => UnitFileState is "enabled" or "enabled-runtime";
}

public sealed record DiscoveredMount(
    string DisplayName,
    string VisiblePath,
    string? RawPath,
    string? Remote,
    bool UsesBindFs,
    bool ManagedByApp,
    string MountUnit,
    string? AutomountUnit,
    string? RawMountUnit,
    string? RawAutomountUnit,
    UnitState? State)
{
    public bool IsCreated { get; init; }

    public IReadOnlyList<UnitState> AutomountStates { get; init; } = Array.Empty<UnitState>();

    public IdentityMapping? Mapping { get; init; }

    public int TimeoutIdleSeconds { get; init; } = 300;

    public IReadOnlyList<string> ManagedUnitFiles =>
        new[] { MountUnit, AutomountUnit, RawMountUnit, RawAutomountUnit }
            .OfType<string>()
            .ToArray();

    public bool IsEnabled =>
        IsCreated
        && ExpectedAutomountCount > 0
        && AutomountStates.Count == ExpectedAutomountCount
        && AutomountStates.All(state => state.IsEnabled);

    public bool IsRunning => State?.IsActive == true;

    public MountStatus Status => IsRunning
        ? MountStatus.Running
        : IsEnabled
            ? MountStatus.Enabled
            : IsCreated
                ? MountStatus.Created
                : MountStatus.NotCreated;

    public bool ShowCreateAction => Status == MountStatus.NotCreated;

    public bool ShowUnitActions => !ShowCreateAction;

    public bool CanRestart => Status is MountStatus.Created or MountStatus.Enabled or MountStatus.Running;

    public bool CanStop => Status is MountStatus.Enabled or MountStatus.Running;

    public bool CanEnable => Status == MountStatus.Created;

    public bool CanDisable => Status is MountStatus.Enabled or MountStatus.Running;

    public bool CanDelete => IsCreated && ManagedByApp;

    public bool CanRebuild =>
        IsCreated
        && ManagedByApp
        && !string.IsNullOrWhiteSpace(Remote)
        && (!UsesBindFs || Mapping is not null);

    public string StatusLabel => Status switch
    {
        MountStatus.NotCreated => "Not created",
        MountStatus.Created => "Created",
        MountStatus.Enabled => "Enabled",
        MountStatus.Running => "Running",
        _ => "Unknown"
    };

    private int ExpectedAutomountCount =>
        (AutomountUnit is null ? 0 : 1) + (RawAutomountUnit is null ? 0 : 1);
}

public sealed record RemoteIdentitySuggestion(uint Uid, uint Gid, string SourcePath, string Warning);

public sealed record GeneratedUnit(string Name, string Content);

public sealed record MountPlan(
    IReadOnlyList<GeneratedUnit> Units,
    IReadOnlyList<string> Directories,
    string NfsAutomountUnit,
    string? BindFsAutomountUnit);

public sealed record HelperRequest(
    string Operation,
    CreateMountRequest? Create = null,
    string? UnitName = null,
    string? StagingDirectory = null,
    IReadOnlyList<string>? UnitNames = null,
    string? ArchiveDirectory = null);
public sealed record HelperResponse(bool Success, string Message, IReadOnlyList<string>? Details = null);

public static class HelperOperations
{
    public const string Create = "create";
    public const string Rebuild = "rebuild";
    public const string Restart = "restart";
    public const string Stop = "stop";
    public const string Enable = "enable";
    public const string Disable = "disable";
    public const string Delete = "delete";

    public static bool IsUnitAction(string? operation) => operation is Restart or Stop or Enable or Disable;

    public static bool IsDelete(string? operation) => operation == Delete;
}
