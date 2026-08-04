namespace NFSMountManager.Domain;

public sealed record AppSettings(string RawMountRoot = "/mnt/.raw", string VisibleMountRoot = "/mnt", int TimeoutIdleSeconds = 300);

public sealed record IdentityMapping(uint LocalUid, uint LocalGid, uint RemoteUid, uint RemoteGid);

public enum MountMode { BindFsMapping, ExactServerIdentity }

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
    public IReadOnlyList<string> ManagedUnitFiles =>
        new[] { MountUnit, AutomountUnit, RawMountUnit, RawAutomountUnit }
            .OfType<string>()
            .ToArray();
}

public sealed record RemoteIdentitySuggestion(uint Uid, uint Gid, string SourcePath, string Warning);

public sealed record GeneratedUnit(string Name, string Content);

public sealed record MountPlan(IReadOnlyList<GeneratedUnit> Units, IReadOnlyList<string> Directories, IReadOnlyList<string> AutomountUnitsToEnable);

public sealed record HelperRequest(string Operation, CreateMountRequest? Create = null, string? UnitName = null);
public sealed record HelperResponse(bool Success, string Message, IReadOnlyList<string>? Details = null);

public static class HelperOperations
{
    public const string Create = "create";
    public const string Start = "start";
    public const string Stop = "stop";
    public const string Enable = "enable";
    public const string Disable = "disable";

    public static bool IsUnitAction(string? operation) => operation is Start or Stop or Enable or Disable;
}
