using NFSMountManager.Domain;

namespace NFSMountManager.Application;

public sealed class MountPlanBuilder(ISystemdEscaper escaper) : IMountPlanBuilder
{
    public const string NfsMountOptions = "noexec,nosuid,nodev,vers=4.1,nofail,soft,timeo=5,retrans=4,noatime,nodiratime,rsize=1048576,wsize=1048576,nconnect=4,x-gvfs-hide";

    private const string Marker = """
# Managed-By=NFSMountManager
# NFSMountManager-Version=1
""";
    public async Task<MountPlan> BuildAsync(CreateMountRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = MountValidation.Validate(request);
        if (errors.Count != 0) throw new ArgumentException(string.Join(Environment.NewLine, errors));

        ct.ThrowIfCancellationRequested();
        var visible = Path.Combine(request.Settings.VisibleMountRoot, request.ShareName);
        var units = new List<GeneratedUnit>();
        var directories = new List<string> { visible };
        string nfsAutomount;
        string? bindFsAutomount = null;

        if (request.Mode == MountMode.BindFsMapping)
        {
            var raw = Path.Combine(request.Settings.RawMountRoot, request.ShareName);
            directories.Add(raw);

            var rawMount = await EscapeUnitNameAsync(raw, "mount", ct);
            var rawAutomount = await EscapeUnitNameAsync(raw, "automount", ct);
            var visibleMount = await EscapeUnitNameAsync(visible, "mount", ct);
            var visibleAutomount = await EscapeUnitNameAsync(visible, "automount", ct);
            var mapping = request.Mapping!;

            units.Add(new(rawMount, RawMount(request, raw, isRaw: true)));
            units.Add(new(rawAutomount, Automount(raw, request.Settings.TimeoutIdleSeconds, $"{request.ShareName} (RAW)")));
            units.Add(new(visibleMount, BindMount(request, raw, visible, rawMount, mapping)));
            units.Add(new(visibleAutomount, BindFsAutomount(visible, request.Settings.TimeoutIdleSeconds, $"Mapped {request.ShareName}", rawMount)));
            nfsAutomount = rawAutomount;
            bindFsAutomount = visibleAutomount;
        }
        else
        {
            var mount = await EscapeUnitNameAsync(visible, "mount", ct);
            var automount = await EscapeUnitNameAsync(visible, "automount", ct);
            units.Add(new(mount, RawMount(request, visible, isRaw: false)));
            units.Add(new(automount, Automount(visible, request.Settings.TimeoutIdleSeconds, request.ShareName)));
            nfsAutomount = automount;
        }

        return new(
            units,
            directories.Distinct(StringComparer.Ordinal).ToArray(),
            nfsAutomount,
            bindFsAutomount);
    }

    private async Task<string> EscapeUnitNameAsync(string path, string suffix, CancellationToken ct)
    {
        var unitName = await escaper.EscapeAsync(path, suffix, ct);
        if (!MountValidation.IsValidUnitName(unitName, suffix))
            throw new InvalidOperationException($"systemd-escape returned an invalid .{suffix} unit name.");

        return unitName;
    }

    private static string RawMount(CreateMountRequest request, string where, bool isRaw) => $"""
{Marker}
[Unit]
Description=NFS {EscapeValue(request.ShareName)}{(isRaw && request.Mode == MountMode.BindFsMapping ? " (RAW. See the mapped ones)" : string.Empty)}
After=network-online.target
Wants=network-online.target

[Mount]
What={EscapeValue(request.Remote)}
Where={EscapeValue(where)}
Type=nfs4
Options={NfsMountOptions}

[Install]
WantedBy=multi-user.target
""";

    private static string BindMount(CreateMountRequest request, string raw, string visible, string rawMount, IdentityMapping mapping) => $"""
{Marker}
[Unit]
Description=Mapped {EscapeValue(request.ShareName)}
DefaultDependencies=no
Conflicts=umount.target
BindsTo={EscapeValue(rawMount)}
After={EscapeValue(rawMount)}

[Mount]
What={EscapeValue(raw)}
Where={EscapeValue(visible)}
Type=fuse.bindfs
Options={BindFsOptions(mapping)}

[Install]
WantedBy=multi-user.target
""";

    private static string BindFsAutomount(string where, int timeout, string description, string rawMount) => $"""
{Marker}
[Unit]
Description={EscapeValue(description)}
DefaultDependencies=no
Requires={EscapeValue(rawMount)}
After=local-fs-pre.target {EscapeValue(rawMount)}
Before=umount.target
Conflicts=umount.target

[Automount]
Where={EscapeValue(where)}
TimeoutIdleSec={timeout}

[Install]
WantedBy=multi-user.target
""";

    private static string Automount(string where, int timeout, string description) => $"""
{Marker}
[Unit]
Description=Automount {EscapeValue(description)}

[Automount]
Where={EscapeValue(where)}
TimeoutIdleSec={timeout}

[Install]
WantedBy=multi-user.target
""";

    private static string EscapeValue(string value) => value.Replace("%", "%%", StringComparison.Ordinal);

    public static string BindFsOptions(IdentityMapping mapping) =>
        $"map={mapping.RemoteUid}/{mapping.LocalUid}:@{mapping.RemoteGid}/@{mapping.LocalGid}";
}

public interface ISystemdEscaper { Task<string> EscapeAsync(string path, string suffix, CancellationToken ct = default); }
