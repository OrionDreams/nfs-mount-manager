using System.Text.Json;
using NFSMountManager.Application;
using NFSMountManager.Domain;
using Tomlyn;

namespace NFSMountManager.Infrastructure;

public sealed class SystemdEscaper(IProcessRunner runner) : ISystemdEscaper
{
    public async Task<string> EscapeAsync(string path, string suffix, CancellationToken ct = default)
    {
        var r = await runner.RunAsync("systemd-escape", ["--path", $"--suffix={suffix}", path], ct);
        if (r.ExitCode != 0) throw new InvalidOperationException(r.Error.Trim());
        return r.Output.Trim();
    }
}

public sealed class IdentityService(IProcessRunner runner) : IIdentityService
{
    public async Task<(uint Uid,uint Gid)> GetCurrentIdentityAsync(CancellationToken ct=default)
    {
        var u=await runner.RunAsync("id",["-u"],ct); var g=await runner.RunAsync("id",["-g"],ct);
        return (uint.Parse(u.Output.Trim()),uint.Parse(g.Output.Trim()));
    }

    public async Task<RemoteIdentitySuggestion?> SuggestRemoteIdentityAsync(string remote, CancellationToken ct = default)
    {
        var find = await runner.RunAsync("findmnt", ["-rn", "-S", remote, "-o", "TARGET"], ct);
        var target = find.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(target)) return null;
        var stat = await runner.RunAsync("stat", ["-c", "%u:%g", target], ct);
        if (stat.ExitCode != 0) return null;
        var parts = stat.Output.Trim().Split(':');
        return new(uint.Parse(parts[0]), uint.Parse(parts[1]), target,
            "Detected from the export root of an existing mount. Files inside the export may use other IDs; verify before creating the mapping.");
    }
}

public sealed class SettingsService : ISettingsService
{
    private static string PathName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NFSMountManager", "config.toml");
    public async Task<AppSettings> LoadAsync(CancellationToken ct = default)
    {
        if (!File.Exists(PathName)) return new();
        var text = await File.ReadAllTextAsync(PathName, ct); var model = Toml.ToModel(text);
        return new((string?)model["raw_mount_root"] ?? "/mnt/.raw", (string?)model["visible_mount_root"] ?? "/mnt", Convert.ToInt32(model["timeout_idle_seconds"] ?? 300));
    }
    public async Task SaveAsync(AppSettings s, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        var text = $"""
raw_mount_root = "{s.RawMountRoot}"
visible_mount_root = "{s.VisibleMountRoot}"
timeout_idle_seconds = {s.TimeoutIdleSeconds}
""";
        await File.WriteAllTextAsync(PathName, text, ct);
    }
}

public sealed class PrivilegedHelperClient(IProcessRunner runner) : IPrivilegedHelperClient
{
    public async Task<HelperResponse> ExecuteAsync(HelperRequest request, CancellationToken ct = default)
    {
        var payload=Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request)));
        var result=await runner.RunAsync("pkexec",["/usr/libexec/nfsmountmanager-helper",payload],ct);
        if (result.ExitCode!=0) return new(false,string.IsNullOrWhiteSpace(result.Error)?result.Output.Trim():result.Error.Trim());
        return JsonSerializer.Deserialize<HelperResponse>(result.Output) ?? new(false,"Invalid helper response.");
    }
}
