using System.Text;
using NFSMountManager.Application;
using NFSMountManager.Domain;
using NFSMountManager.Infrastructure;

namespace NFSMountManager.Helper;

public sealed class PrivilegedOperationService(IProcessRunner runner, IMountPlanBuilder planBuilder)
{
    private const string UnitDirectory = "/etc/systemd/system";
    private const string ManagedMarker = "Managed-By=NFSMountManager";

    public async Task<HelperResponse> ExecuteAsync(HelperRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateRequest(request);

        return request.Operation switch
        {
            HelperOperations.Create => await CreateAsync(request.Create!, request.StagingDirectory, ct),
            _ when HelperOperations.IsUnitAction(request.Operation) => await ExecuteUnitActionAsync(
                request.Operation,
                request.UnitName!,
                ct),
            _ => throw new ArgumentException("Unsupported operation.")
        };
    }

    private async Task<HelperResponse> CreateAsync(
        CreateMountRequest request,
        string? stagingDirectory,
        CancellationToken ct)
    {
        var plan = await planBuilder.BuildAsync(request, ct);
        ValidatePlan(plan);
        var stagedUnits = ReadStagedUnits(stagingDirectory, plan);

        foreach (var directory in plan.Directories) SecureCreateDirectory(directory);

        var changes = new List<UnitFileChange>();
        var enabledAutomounts = new List<string>();
        var systemdStateChanged = false;
        try
        {
            foreach (var unit in plan.Units)
            {
                ct.ThrowIfCancellationRequested();
                var destination = GetUnitDestination(unit.Name);
                var change = PrepareUnitFileChange(destination, request.OverwriteExisting);
                changes.Add(change);
                AtomicWrite(destination, stagedUnits[unit.Name]);
            }

            var written = changes.Select(change => change.Destination).ToArray();
            EnsureSuccess(await runner.RunAsync("systemd-analyze", ["verify", .. written], ct));
            EnsureSuccess(await runner.RunAsync("systemctl", ["daemon-reload"], ct));
            systemdStateChanged = true;

            foreach (var automount in plan.AutomountUnitsToEnable)
            {
                EnsureSuccess(await runner.RunAsync("systemctl", ["enable", "--now", automount], ct));
                enabledAutomounts.Add(automount);
            }

            return new(true, "Mount created.", written);
        }
        catch
        {
            if (systemdStateChanged)
            {
                foreach (var automount in enabledAutomounts)
                    await TryRunAsync("systemctl", ["disable", "--now", automount]);
                await TryRunAsync("systemctl", ["daemon-reload"]);
            }

            Rollback(changes);
            throw;
        }
    }

    private async Task<HelperResponse> ExecuteUnitActionAsync(
        string operation,
        string unitName,
        CancellationToken ct)
    {
        var arguments = operation switch
        {
            HelperOperations.Start => new[] { "start", unitName },
            HelperOperations.Stop => new[] { "stop", unitName },
            HelperOperations.Enable => new[] { "enable", unitName },
            HelperOperations.Disable => new[] { "disable", unitName },
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

        EnsureSuccess(await runner.RunAsync("systemctl", arguments, ct));
        return new(true, $"{operation} completed for {unitName}.");
    }

    private static void ValidateRequest(HelperRequest request)
    {
        if (request.Operation == HelperOperations.Create)
        {
            if (request.Create is null || request.UnitName is not null)
                throw new ArgumentException("Create requests must contain only a create payload.");
            if (request.StagingDirectory is not null && !Path.IsPathFullyQualified(request.StagingDirectory))
                throw new ArgumentException("The staging directory must be an absolute path.");

            var errors = MountValidation.Validate(request.Create);
            if (errors.Count != 0) throw new ArgumentException(string.Join(Environment.NewLine, errors));

            var visible = Path.Combine(request.Create.Settings.VisibleMountRoot, request.Create.ShareName);
            if (!MountValidation.IsSafeMountPath(visible))
                throw new UnauthorizedAccessException("Visible mount paths must remain below /mnt.");

            if (request.Create.Mode == MountMode.BindFsMapping)
            {
                var raw = Path.Combine(request.Create.Settings.RawMountRoot, request.Create.ShareName);
                if (!MountValidation.IsSafeMountPath(raw))
                    throw new UnauthorizedAccessException("Raw mount paths must remain below /mnt.");
            }

            return;
        }

        if (!HelperOperations.IsUnitAction(request.Operation)
            || request.Create is not null
            || request.StagingDirectory is not null)
            throw new ArgumentException("Unsupported or malformed helper request.");
        if (!MountValidation.IsValidUnitName(request.UnitName, "mount")
            && !MountValidation.IsValidUnitName(request.UnitName, "automount"))
            throw new ArgumentException("Invalid unit name.");
    }

    private static void ValidatePlan(MountPlan plan)
    {
        if (plan.Units.Count == 0) throw new InvalidOperationException("The generated mount plan is empty.");
        if (plan.Units.Select(unit => unit.Name).Distinct(StringComparer.Ordinal).Count() != plan.Units.Count)
            throw new InvalidOperationException("The generated mount plan contains duplicate unit names.");

        foreach (var directory in plan.Directories)
        {
            if (!MountValidation.IsSafeMountPath(directory))
                throw new UnauthorizedAccessException("Generated mount directories must remain below /mnt.");
        }

        foreach (var unit in plan.Units)
        {
            if (!MountValidation.IsValidUnitName(unit.Name, "mount")
                && !MountValidation.IsValidUnitName(unit.Name, "automount"))
                throw new InvalidOperationException("The generated mount plan contains an invalid unit name.");
            if (string.IsNullOrWhiteSpace(unit.Content) || unit.Content.Contains('\0'))
                throw new InvalidOperationException("The generated mount plan contains invalid unit content.");
        }
    }

    private static IReadOnlyDictionary<string, string> ReadStagedUnits(string? stagingDirectory, MountPlan plan)
    {
        var expected = plan.Units.ToDictionary(unit => unit.Name, unit => unit.Content, StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(stagingDirectory)) return expected;

        var fullPath = Path.GetFullPath(stagingDirectory);
        var directory = new DirectoryInfo(fullPath);
        if (!directory.Exists || directory.LinkTarget is not null)
            throw new InvalidDataException("The staging directory does not exist or is a symbolic link.");

        var parent = directory.Parent;
        if (parent is null
            || !string.Equals(parent.Name, ".nfsmountmanager", StringComparison.Ordinal)
            || parent.LinkTarget is not null)
            throw new UnauthorizedAccessException("The staging directory must be below ~/.nfsmountmanager.");

        var staged = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var unit in expected)
        {
            var file = new FileInfo(Path.Combine(fullPath, unit.Key));
            if (!file.Exists || file.LinkTarget is not null)
                throw new InvalidDataException($"Staged unit file '{unit.Key}' is missing or is a symbolic link.");

            var content = File.ReadAllText(file.FullName);
            if (!string.Equals(content, unit.Value, StringComparison.Ordinal))
                throw new InvalidDataException($"Staged unit file '{unit.Key}' does not match the validated mount plan.");

            staged.Add(unit.Key, content);
        }

        var expectedNames = expected.Keys.ToHashSet(StringComparer.Ordinal);
        var extraFiles = directory.EnumerateFiles()
            .Select(file => file.Name)
            .Where(name => !expectedNames.Contains(name))
            .ToArray();
        if (extraFiles.Length != 0)
            throw new InvalidDataException($"The staging directory contains unexpected files: {string.Join(", ", extraFiles)}.");

        return staged;
    }

    private static UnitFileChange PrepareUnitFileChange(string destination, bool overwriteExisting)
    {
        EnsureSafeDestination(destination);
        var file = new FileInfo(destination);
        if (!file.Exists)
            return new(destination, false, null);

        if (!overwriteExisting)
            throw new IOException($"{destination} already exists.");
        if (!File.ReadAllText(destination).Contains(ManagedMarker, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Refusing to overwrite an unmanaged unit file.");

        var backup = $"{destination}.nfsmountmanager-backup-{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}";
        File.Copy(destination, backup, false);
        return new(destination, true, backup);
    }

    private static string GetUnitDestination(string unitName)
    {
        var destination = Path.GetFullPath(Path.Combine(UnitDirectory, unitName));
        if (!string.Equals(Path.GetDirectoryName(destination), UnitDirectory, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Unit destination is outside the systemd unit directory.");
        return destination;
    }

    private static void EnsureSafeDestination(string destination)
    {
        if (!string.Equals(Path.GetDirectoryName(destination), UnitDirectory, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Unit destination is outside the systemd unit directory.");

        if (new DirectoryInfo(UnitDirectory).LinkTarget is not null)
            throw new UnauthorizedAccessException("Refusing to follow a symbolic link as the systemd unit directory.");

        var file = new FileInfo(destination);
        if (file.LinkTarget is not null || Directory.Exists(destination))
            throw new UnauthorizedAccessException("Refusing to follow a symlink or directory as a unit destination.");
    }

    private static void SecureCreateDirectory(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (!MountValidation.IsSafeMountPath(fullPath))
            throw new UnauthorizedAccessException("Mount directories must be below /mnt.");

        EnsureNotSymlink("/mnt");
        var relative = fullPath["/mnt".Length..].Trim('/');
        var current = "/mnt";
        foreach (var segment in relative.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            if (!Directory.Exists(current)) Directory.CreateDirectory(current);
            EnsureNotSymlink(current);
        }
    }

    private static void EnsureNotSymlink(string path)
    {
        var info = new DirectoryInfo(path);
        if (info.LinkTarget is not null)
            throw new UnauthorizedAccessException("Refusing to follow a symbolic link in a mount path.");
    }

    private static void AtomicWrite(string destination, string content)
    {
        var temporaryPath = $"{destination}.tmp-{Guid.NewGuid():N}";
        try
        {
            using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                4096,
                FileOptions.WriteThrough))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                writer.Write(content);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(temporaryPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            File.Move(temporaryPath, destination, true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private static void Rollback(IEnumerable<UnitFileChange> changes)
    {
        foreach (var change in changes.Reverse())
        {
            try
            {
                if (change.Existed)
                {
                    File.Move(change.BackupPath!, change.Destination, true);
                }
                else if (File.Exists(change.Destination))
                {
                    File.Delete(change.Destination);
                }
            }
            catch
            {
                // Preserve the original failure; the helper remains fail-closed.
            }
        }
    }

    private async Task TryRunAsync(string file, IEnumerable<string> args)
    {
        try
        {
            await runner.RunAsync(file, args, CancellationToken.None);
        }
        catch
        {
            // Rollback is best effort after the primary operation has failed.
        }
    }

    private static void EnsureSuccess(ProcessResult result)
    {
        if (result.ExitCode == 0) return;
        var message = string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error;
        throw new InvalidOperationException(message.Trim());
    }

    private sealed record UnitFileChange(string Destination, bool Existed, string? BackupPath);
}
