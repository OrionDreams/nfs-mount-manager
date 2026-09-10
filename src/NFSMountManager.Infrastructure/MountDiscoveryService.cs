using System.Globalization;
using NFSMountManager.Application;
using NFSMountManager.Domain;

namespace NFSMountManager.Infrastructure;

public sealed class MountDiscoveryService(IProcessRunner runner) : IMountDiscoveryService
{
    private const string SystemdUnitDirectory = "/etc/systemd/system";

    public async Task<IReadOnlyList<DiscoveredMount>> DiscoverAsync(CancellationToken ct = default)
    {
        var files = EnumerateUnitFiles();
        var parsed = files
            .Select(ParseSafely)
            .Where(unit => unit is not null)
            .Cast<ParsedUnit>()
            .ToList();

        var bindFsSources = parsed
            .Where(unit => unit.Kind == UnitKind.Mount && unit.Type == "fuse.bindfs")
            .Select(unit => unit.What)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        var mounts = new List<DiscoveredMount>();
        foreach (var mount in parsed.Where(unit => IsSupportedMount(unit, bindFsSources)))
        {
            ct.ThrowIfCancellationRequested();

            var automount = parsed.FirstOrDefault(unit =>
                unit.Kind == UnitKind.Automount && string.Equals(unit.Where, mount.Where, StringComparison.Ordinal));
            var usesBindFs = string.Equals(mount.Type, "fuse.bindfs", StringComparison.Ordinal);
            var rawMount = usesBindFs
                ? parsed.FirstOrDefault(unit =>
                    unit.Kind == UnitKind.Mount && string.Equals(unit.Where, mount.What, StringComparison.Ordinal))
                : null;
            var rawAutomount = rawMount is null
                ? null
                : parsed.FirstOrDefault(unit =>
                    unit.Kind == UnitKind.Automount && string.Equals(unit.Where, rawMount.Where, StringComparison.Ordinal));
            var state = await ReadStateAsync(mount.Name, ct);
            var automountStates = await ReadStatesAsync(
                new[] { automount?.Name, rawAutomount?.Name }.OfType<string>(),
                ct);
            var visiblePath = mount.Where!;
            var displayName = Path.GetFileName(visiblePath) ?? visiblePath;
            var isCreated = IsCreated(mount, automount, usesBindFs, rawMount, rawAutomount);

            mounts.Add(new DiscoveredMount(
                displayName,
                visiblePath,
                usesBindFs ? rawMount?.Where : null,
                usesBindFs ? rawMount?.What : mount.What,
                usesBindFs,
                mount.Managed,
                mount.Name,
                automount?.Name,
                rawMount?.Name,
                rawAutomount?.Name,
                state)
            {
                IsCreated = isCreated,
                AutomountStates = automountStates,
                Mapping = usesBindFs ? ParseIdentityMapping(mount.Options) : null,
                TimeoutIdleSeconds = automount?.TimeoutIdleSeconds
                    ?? rawAutomount?.TimeoutIdleSeconds
                    ?? 300
            });
        }

        return mounts
            .OrderBy(mount => mount.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static IReadOnlyList<string> EnumerateUnitFiles()
    {
        if (!Directory.Exists(SystemdUnitDirectory)) return [];

        try
        {
            return Directory.EnumerateFiles(SystemdUnitDirectory, "*.mount")
                .Concat(Directory.EnumerateFiles(SystemdUnitDirectory, "*.automount"))
                .ToArray();
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }

    private async Task<UnitState?> ReadStateAsync(string name, CancellationToken ct)
    {
        var result = await runner.RunAsync(
            "systemctl",
            ["show", name, "--property=ActiveState,SubState,UnitFileState", "--value"],
            ct);
        if (result.ExitCode != 0) return null;

        var values = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return values.Length >= 3 ? new UnitState(name, values[0], values[1], values[2]) : null;
    }

    private async Task<IReadOnlyList<UnitState>> ReadStatesAsync(IEnumerable<string> names, CancellationToken ct)
    {
        var states = new List<UnitState>();
        foreach (var name in names)
        {
            var state = await ReadStateAsync(name, ct);
            if (state is not null) states.Add(state);
        }

        return states;
    }

    private static bool IsCreated(
        ParsedUnit mount,
        ParsedUnit? automount,
        bool usesBindFs,
        ParsedUnit? rawMount,
        ParsedUnit? rawAutomount)
    {
        if (automount is null || string.IsNullOrWhiteSpace(mount.Where) || !Directory.Exists(mount.Where))
            return false;

        if (!usesBindFs) return true;

        return rawMount is not null
            && rawAutomount is not null
            && !string.IsNullOrWhiteSpace(rawMount.Where)
            && Directory.Exists(rawMount.Where);
    }

    private static bool IsSupportedMount(ParsedUnit unit, IReadOnlySet<string> bindFsSources) =>
        unit.Kind == UnitKind.Mount
        && !string.IsNullOrWhiteSpace(unit.Where)
        && (unit.Type == "fuse.bindfs"
            || (unit.Type is "nfs" or "nfs4"
                && !bindFsSources.Contains(unit.Where)));

    private static ParsedUnit? ParseSafely(string file)
    {
        try
        {
            return Parse(file);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static ParsedUnit Parse(string file)
    {
        var lines = File.ReadAllLines(file);
        var section = string.Empty;
        string? what = null;
        string? where = null;
        string? type = null;
        string? options = null;
        int? timeoutIdleSeconds = null;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line;
                continue;
            }

            var separator = line.IndexOf('=');
            if (separator < 1) continue;

            var key = line[..separator];
            var value = line[(separator + 1)..];
            if (section == "[Mount]")
            {
                if (key == "What") what = value;
                if (key == "Where") where = value;
                if (key == "Type") type = value;
                if (key == "Options") options = value;
            }
            else if (section == "[Automount]" && key == "Where")
            {
                where = value;
            }
            else if (section == "[Automount]"
                && key == "TimeoutIdleSec"
                && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var timeout)
                && timeout >= 0)
            {
                timeoutIdleSeconds = timeout;
            }
        }

        var kind = file.EndsWith(".automount", StringComparison.OrdinalIgnoreCase)
            ? UnitKind.Automount
            : UnitKind.Mount;
        var managed = lines.Any(line => line.Contains("Managed-By=NFSMountManager", StringComparison.Ordinal));
        return new(Path.GetFileName(file), kind, what, where, type, options, timeoutIdleSeconds, managed);
    }

    private static IdentityMapping? ParseIdentityMapping(string? options)
    {
        var mapOption = options?
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(option => option.StartsWith("map=", StringComparison.Ordinal));
        if (mapOption is null) return null;

        var mapping = mapOption["map=".Length..].Split(':');
        if (mapping.Length != 2) return null;

        var users = mapping[0].Split('/');
        var groups = mapping[1].Split('/');
        if (users.Length != 2
            || groups.Length != 2
            || groups[0].Length < 2
            || groups[1].Length < 2
            || groups[0][0] != '@'
            || groups[1][0] != '@'
            || !uint.TryParse(users[0], NumberStyles.None, CultureInfo.InvariantCulture, out var remoteUid)
            || !uint.TryParse(users[1], NumberStyles.None, CultureInfo.InvariantCulture, out var localUid)
            || !uint.TryParse(groups[0][1..], NumberStyles.None, CultureInfo.InvariantCulture, out var remoteGid)
            || !uint.TryParse(groups[1][1..], NumberStyles.None, CultureInfo.InvariantCulture, out var localGid))
            return null;

        return new IdentityMapping(localUid, localGid, remoteUid, remoteGid);
    }

    private enum UnitKind
    {
        Mount,
        Automount
    }

    private sealed record ParsedUnit(
        string Name,
        UnitKind Kind,
        string? What,
        string? Where,
        string? Type,
        string? Options,
        int? TimeoutIdleSeconds,
        bool Managed);
}
