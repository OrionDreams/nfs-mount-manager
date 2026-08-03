using NFSMountManager.Domain;

namespace NFSMountManager.Application;

public sealed class MountPlanBuilder(ISystemdEscaper escaper) : IMountPlanBuilder
{
    private const string Marker = """
# Managed-By=NFSMountManager
# NFSMountManager-Version=1
""";
    public async Task<MountPlan> BuildAsync(CreateMountRequest r, CancellationToken ct = default)
    {
        var errors = MountValidation.Validate(r);
        if (errors.Count != 0) throw new ArgumentException(string.Join(Environment.NewLine, errors));
        var visible = Path.Combine(r.Settings.VisibleMountRoot, r.ShareName);
        var units = new List<GeneratedUnit>(); var dirs = new List<string> { visible }; var autos = new List<string>();
        if (r.Mode == MountMode.BindFsMapping)
        {
            var raw = Path.Combine(r.Settings.RawMountRoot, r.ShareName); dirs.Add(raw);
            var rawMount = await escaper.EscapeAsync(raw, "mount", ct); var rawAuto = await escaper.EscapeAsync(raw, "automount", ct);
            var visMount = await escaper.EscapeAsync(visible, "mount", ct); var visAuto = await escaper.EscapeAsync(visible, "automount", ct);
            var m = r.Mapping!;
            units.Add(new(rawMount, RawMount(r, raw)));
            units.Add(new(rawAuto, Automount(raw, r.Settings.TimeoutIdleSeconds, $"raw NFS {r.ShareName}")));
            units.Add(new(visMount, BindMount(r, raw, visible, rawMount, m)));
            units.Add(new(visAuto, Automount(visible, r.Settings.TimeoutIdleSeconds, $"mapped NFS {r.ShareName}")));
            autos.Add(rawAuto); autos.Add(visAuto);
        }
        else
        {
            var mount = await escaper.EscapeAsync(visible, "mount", ct); var auto = await escaper.EscapeAsync(visible, "automount", ct);
            units.Add(new(mount, RawMount(r, visible)));
            units.Add(new(auto, Automount(visible, r.Settings.TimeoutIdleSeconds, $"NFS {r.ShareName}")));
            autos.Add(auto);
        }
        return new(units, dirs, autos);
    }

    private static string RawMount(CreateMountRequest r, string where) => $"""
{Marker}
[Unit]
Description=NFS {r.ShareName}
After=network-online.target
Wants=network-online.target

[Mount]
What={r.Remote}
Where={where}
Type=nfs
Options=rw,noexec,nosuid,nodev,vers=4.1,nofail,soft,timeo=5,retrans=4,noatime,nodiratime,rsize=1048576,wsize=1048576,nconnect=4,x-gvfs-hide
""";

    private static string BindMount(CreateMountRequest r, string raw, string visible, string rawMount, IdentityMapping m) => $"""
{Marker}
[Unit]
Description=Mapped NFS {r.ShareName}
Requires={rawMount}
After={rawMount}

[Mount]
What={raw}
Where={visible}
Type=fuse.bindfs
Options=map={m.RemoteUid}/{m.LocalUid}:@{m.RemoteGid}/@{m.LocalGid}
""";

    private static string Automount(string where, int timeout, string description) => $"""
{Marker}
[Unit]
Description=Automount {description}

[Automount]
Where={where}
TimeoutIdleSec={timeout}

[Install]
WantedBy=multi-user.target
""";
}

public interface ISystemdEscaper { Task<string> EscapeAsync(string path, string suffix, CancellationToken ct = default); }
