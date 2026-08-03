using System.Diagnostics;

namespace NFSMountManager.Infrastructure;

public sealed record ProcessResult(int ExitCode, string Output, string Error);
public interface IProcessRunner { Task<ProcessResult> RunAsync(string file, IEnumerable<string> args, CancellationToken ct = default); }

public sealed class ProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> RunAsync(string file, IEnumerable<string> args, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Unable to start {file}.");
        var output = p.StandardOutput.ReadToEndAsync(ct); var error = p.StandardError.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        return new(p.ExitCode, await output, await error);
    }
}
