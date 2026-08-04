using NFSMountManager.Domain;

namespace NFSMountManager.Application;

public sealed class MountPlanBuilder(ISystemdEscaper escaper) : IMountPlanBuilder
{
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
        var automounts = new List<string>();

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
            units.Add(new(rawAutomount, Automount(raw, request.Settings.TimeoutIdleSeconds, $"{request.ShareName} (RAW)", afterNetwork: true)));
            units.Add(new(visibleMount, BindMount(request, raw, visible, rawMount, mapping)));
            units.Add(new(visibleAutomount, Automount(visible, request.Settings.TimeoutIdleSeconds, $"mapped {request.ShareName}")));
            automounts.Add(rawAutomount);
            automounts.Add(visibleAutomount);
        }
        else
        {
            var mount = await EscapeUnitNameAsync(visible, "mount", ct);
            var automount = await EscapeUnitNameAsync(visible, "automount", ct);
            units.Add(new(mount, RawMount(request, visible, isRaw: false)));
            units.Add(new(automount, Automount(visible, request.Settings.TimeoutIdleSeconds, request.ShareName, afterNetwork: true)));
            automounts.Add(automount);
        }

        return new(units, directories.Distinct(StringComparer.Ordinal).ToArray(), automounts);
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
Options=noexec,nosuid,nodev,vers=4.1,nofail,soft,timeo=5,retrans=4,noatime,nodiratime,rsize=1048576,wsize=1048576,nconnect=4,x-gvfs-hide

[Install]
WantedBy=multi-user.target
""";

    private static string BindMount(CreateMountRequest request, string raw, string visible, string rawMount, IdentityMapping mapping) => $"""
{Marker}
[Unit]
Description=Mapped {EscapeValue(request.ShareName)}
Requires={EscapeValue(rawMount)}
After={EscapeValue(rawMount)}

[Mount]
What={EscapeValue(raw)}
Where={EscapeValue(visible)}
Type=fuse.bindfs
Options=map={mapping.RemoteUid}/{mapping.LocalUid}:@{mapping.RemoteGid}/@{mapping.LocalGid}
""";

    private static string Automount(string where, int timeout, string description, bool afterNetwork = false) => $"""
{Marker}
[Unit]
Description=Automount {EscapeValue(description)}
{(afterNetwork ? "After=network-online.target\n" : string.Empty)}

[Automount]
Where={EscapeValue(where)}
TimeoutIdleSec={timeout}

[Install]
WantedBy=multi-user.target
""";

    private static string EscapeValue(string value) => value.Replace("%", "%%", StringComparison.Ordinal);
}

public interface ISystemdEscaper { Task<string> EscapeAsync(string path, string suffix, CancellationToken ct = default); }
