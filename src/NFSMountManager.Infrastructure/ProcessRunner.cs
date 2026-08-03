using System.ComponentModel;
using System.Diagnostics;

namespace NFSMountManager.Infrastructure;

public sealed record ProcessResult(int ExitCode, string Output, string Error);
public interface IProcessRunner { Task<ProcessResult> RunAsync(string file, IEnumerable<string> args, CancellationToken ct = default); }

public sealed class ProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> RunAsync(string file, IEnumerable<string> args, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        ArgumentNullException.ThrowIfNull(args);

        var startInfo = new ProcessStartInfo(file)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var arg in args) startInfo.ArgumentList.Add(arg);

        using var process = StartProcess(startInfo, file);
        try
        {
            var outputTask = process.StandardOutput.ReadToEndAsync(ct);
            var errorTask = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            return new(process.ExitCode, await outputTask, await errorTask);
        }
        catch
        {
            KillIfRunning(process);
            throw;
        }
    }

    private static Process StartProcess(ProcessStartInfo startInfo, string file)
    {
        try
        {
            return Process.Start(startInfo) ?? throw new InvalidOperationException($"Unable to start {file}.");
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException($"Unable to start {file}.", ex);
        }
    }

    private static void KillIfRunning(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // The process exited while cancellation or failure was being handled.
        }
    }
}
