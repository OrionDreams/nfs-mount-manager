using System.Text;
using NFSMountManager.Application;
using NFSMountManager.Domain;
using NFSMountManager.Infrastructure;

namespace NFSMountManager.Helper;

public sealed class PrivilegedOperationService(IProcessRunner runner, IMountPlanBuilder planBuilder)
{
    private const string UnitDirectory = "/etc/systemd/system";
    private const string PreflightDirectory = "/tmp/nfs-mount-manager";
    private const string ManagedMarker = "Managed-By=NFSMountManager";

    public async Task<HelperResponse> ExecuteAsync(HelperRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateRequest(request);

        return request.Operation switch
        {
            HelperOperations.Create => await CreateAsync(
                request.Create!,
                request.StagingDirectory,
                rebuild: false,
                expectedUnitNames: null,
                ct: ct),
            HelperOperations.Rebuild => await CreateAsync(
                request.Create!,
                request.StagingDirectory,
                rebuild: true,
                expectedUnitNames: request.UnitNames!,
                ct: ct),
            HelperOperations.Delete => await DeleteAsync(
                request.UnitNames!,
                request.ArchiveDirectory!,
                ct),
            _ when HelperOperations.IsUnitAction(request.Operation) => await ExecuteUnitActionAsync(
                request.Operation,
                request.UnitNames ?? [request.UnitName!],
                ct),
            _ => throw new ArgumentException("Unsupported operation.")
        };
    }

    private async Task<HelperResponse> CreateAsync(
        CreateMountRequest request,
        string? stagingDirectory,
        bool rebuild,
        IReadOnlyList<string>? expectedUnitNames,
        CancellationToken ct)
    {
        var plan = await planBuilder.BuildAsync(request, ct);
        ValidatePlan(plan);
        if (rebuild) ValidateRebuildUnitSet(plan, expectedUnitNames!);
        var stagedUnits = ReadStagedUnits(stagingDirectory, plan);
        await PreflightMountAsync(request, ct);

        var changes = new List<UnitFileChange>();
        var activatedAutomounts = new List<string>();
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
            await RunCheckedAsync(
                "systemd-analyze",
                ["verify", .. written],
                "Initial systemd unit verification",
                ct);
            await RunCheckedAsync(
                "systemctl",
                ["daemon-reload"],
                "systemd daemon reload",
                ct);
            await RunCheckedAsync(
                "systemd-analyze",
                ["verify", .. written],
                "Post-reload systemd unit verification",
                ct);

            // Keep these operations explicit and ordered: the raw NFS automount
            // must be enabled before the bindfs automount can be started.
            activatedAutomounts.Add(plan.NfsAutomountUnit);
            if (rebuild)
                await RestartAutomountAsync(plan.NfsAutomountUnit, plan.NfsAutomountUnit, request, ct);
            else
                await EnableAutomountAsync(plan.NfsAutomountUnit, plan.NfsAutomountUnit, request, ct);

            if (plan.BindFsAutomountUnit is { } bindFsAutomount)
            {
                activatedAutomounts.Add(bindFsAutomount);
                if (rebuild)
                    await RestartAutomountAsync(bindFsAutomount, plan.NfsAutomountUnit, request, ct);
                else
                    await EnableAutomountAsync(bindFsAutomount, plan.NfsAutomountUnit, request, ct);
            }

            return new(true, rebuild ? "Mount rebuilt." : "Mount created.", written);
        }
        catch
        {
            if (rebuild)
            {
                Rollback(changes);
                if (changes.Count != 0)
                    await TryRunAsync("systemctl", ["daemon-reload"]);
                foreach (var automount in activatedAutomounts)
                    await TryRunAsync("systemctl", ["restart", automount]);
            }
            else
            {
                foreach (var automount in activatedAutomounts)
                    await TryRunAsync("systemctl", ["disable", "--now", automount]);
                Rollback(changes);
                if (changes.Count != 0)
                    await TryRunAsync("systemctl", ["daemon-reload"]);
            }

            throw;
        }
    }

    private async Task<HelperResponse> DeleteAsync(
        IReadOnlyList<string> unitNames,
        string archiveDirectory,
        CancellationToken ct)
    {
        var unitContents = ReadManagedUnitContents(unitNames);

        // Stop in the dependency-safe order supplied by the unprivileged client:
        // visible automount, visible mount, raw automount, raw mount.
        foreach (var unitName in unitNames)
            await RunCheckedAsync("systemctl", ["stop", unitName], $"Stop {unitName}", ct);

        foreach (var unitName in unitNames.Where(IsAutomountUnit))
            await RunCheckedAsync("systemctl", ["disable", unitName], $"Disable {unitName}", ct);

        await EnsureUnitsInactiveAsync(unitNames, ct);
        ArchiveUnitFiles(archiveDirectory, unitContents);

        try
        {
            foreach (var unitName in unitContents.Keys)
                File.Delete(GetUnitDestination(unitName));

            await RunCheckedAsync(
                "systemctl",
                ["daemon-reload"],
                "Reload systemd after deleting mount units",
                ct);
        }
        catch
        {
            RestoreUnitFiles(unitContents);
            await TryRunAsync("systemctl", ["daemon-reload"]);
            throw;
        }

        return new(true, "Delete completed.", [archiveDirectory]);
    }

    private async Task PreflightMountAsync(CreateMountRequest request, CancellationToken ct)
    {
        var root = Path.Combine(PreflightDirectory, Guid.NewGuid().ToString("N"));
        var rawPath = Path.Combine(root, "raw");
        var visiblePath = Path.Combine(root, "visible");
        var rawMounted = false;
        var bindFsMounted = false;

        try
        {
            EnsurePreflightDirectory(root);
            Directory.CreateDirectory(rawPath);

            var nfsResult = await runner.RunAsync(
                "mount",
                ["-t", "nfs4", "-o", MountPlanBuilder.NfsMountOptions, request.Remote, rawPath],
                ct);
            EnsurePreflightSuccess(nfsResult, $"NFS preflight mount for '{request.Remote}'", request.Remote);
            rawMounted = true;

            if (request.Mode == MountMode.BindFsMapping)
            {
                Directory.CreateDirectory(visiblePath);
                var bindFsResult = await runner.RunAsync(
                    "mount",
                    ["-t", "fuse.bindfs", "-o", MountPlanBuilder.BindFsOptions(request.Mapping!), rawPath, visiblePath],
                    ct);
                EnsurePreflightSuccess(bindFsResult, "bindfs preflight mount", request.Remote);
                bindFsMounted = true;
            }
        }
        finally
        {
            if (bindFsMounted)
                await TryRunAsync("umount", [visiblePath]);
            if (rawMounted)
                await TryRunAsync("umount", [rawPath]);

            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch
            {
                // Preserve the temporary directory if cleanup needs manual attention.
            }
        }
    }

    private static void EnsurePreflightDirectory(string path)
    {
        var parent = new DirectoryInfo(PreflightDirectory);
        if (parent.Exists && parent.LinkTarget is not null)
            throw new UnauthorizedAccessException($"Refusing to use symlinked preflight directory '{PreflightDirectory}'.");

        parent.Create();
        if (OperatingSystem.IsLinux())
            File.SetUnixFileMode(PreflightDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var directory = new DirectoryInfo(path);
        if (directory.Exists)
            throw new IOException($"Preflight directory '{path}' already exists.");

        directory.Create();
        if (OperatingSystem.IsLinux())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static void EnsurePreflightSuccess(ProcessResult result, string step, string remote)
    {
        if (result.ExitCode == 0) return;

        var details = string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error;
        throw new InvalidOperationException(
            BuildMountFailureMessage(remote, $"{step} failed: {details.Trim()}", details.Trim()));
    }

    private async Task<HelperResponse> ExecuteUnitActionAsync(
        string operation,
        IReadOnlyList<string> unitNames,
        CancellationToken ct)
    {
        foreach (var unitName in unitNames)
        {
            var arguments = operation switch
            {
                HelperOperations.Restart => new[] { "restart", unitName },
                HelperOperations.Stop => new[] { "stop", unitName },
                HelperOperations.Enable => new[] { "enable", unitName },
                HelperOperations.Disable => new[] { "disable", unitName },
                _ => throw new ArgumentOutOfRangeException(nameof(operation))
            };

            await RunCheckedAsync(
                "systemctl",
                arguments,
                $"{operation} {unitName}",
                ct);
        }

        var message = operation switch
        {
            HelperOperations.Restart => "Restart completed.",
            HelperOperations.Stop => "Stop completed.",
            HelperOperations.Enable => "Enable completed.",
            HelperOperations.Disable => "Disable completed.",
            _ => "Operation completed."
        };
        return new(true, message, unitNames);
    }

    private async Task EnableAutomountAsync(
        string automountUnit,
        string diagnosticAutomountUnit,
        CreateMountRequest request,
        CancellationToken ct)
    {
        try
        {
            await RunCheckedAsync(
                "systemctl",
                ["enable", "--now", automountUnit],
                $"Enable and start {automountUnit}",
                ct);
        }
        catch (Exception ex)
        {
            var details = await ReadUnitStatusAsync(ToMountUnitName(diagnosticAutomountUnit));
            var message = BuildMountFailureMessage(request.Remote, ex.Message, details);
            throw new InvalidOperationException(message, ex);
        }
    }

    private async Task RestartAutomountAsync(
        string automountUnit,
        string diagnosticAutomountUnit,
        CreateMountRequest request,
        CancellationToken ct)
    {
        try
        {
            await RunCheckedAsync(
                "systemctl",
                ["restart", automountUnit],
                $"Restart {automountUnit} after rebuild",
                ct);
        }
        catch (Exception ex)
        {
            var details = await ReadUnitStatusAsync(ToMountUnitName(diagnosticAutomountUnit));
            var message = BuildMountFailureMessage(request.Remote, ex.Message, details);
            throw new InvalidOperationException(message, ex);
        }
    }

    private async Task<string> ReadUnitStatusAsync(string unitName)
    {
        try
        {
            var result = await runner.RunAsync(
                "systemctl",
                ["status", "--no-pager", "--full", unitName],
                CancellationToken.None);
            return string.Join(
                    Environment.NewLine,
                    new[] { result.Output.Trim(), result.Error.Trim() }
                        .Where(text => !string.IsNullOrWhiteSpace(text)))
                .Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string BuildMountFailureMessage(string remote, string failure, string details)
    {
        if (details.Contains("No such file or directory", StringComparison.OrdinalIgnoreCase))
        {
            return $"The NFS server reported that the remote path '{remote}' does not exist or is not exported. "
                + $"Check the export path and its capitalization.{Environment.NewLine}{Environment.NewLine}"
                + $"Systemd details:{Environment.NewLine}{details}";
        }

        if (details.Contains("Permission denied", StringComparison.OrdinalIgnoreCase))
        {
            return $"The NFS server denied access to the remote path '{remote}'. "
                + $"Check the export permissions and client access rules.{Environment.NewLine}{Environment.NewLine}"
                + $"Systemd details:{Environment.NewLine}{details}";
        }

        return string.IsNullOrWhiteSpace(details)
            ? failure
            : $"{failure}{Environment.NewLine}{Environment.NewLine}Systemd details:{Environment.NewLine}{details}";
    }

    private static string ToMountUnitName(string automountUnit)
    {
        const string suffix = ".automount";
        if (!automountUnit.EndsWith(suffix, StringComparison.Ordinal))
            return automountUnit;
        return $"{automountUnit[..^suffix.Length]}.mount";
    }

    private static void ValidateRequest(HelperRequest request)
    {
        if (request.Operation is HelperOperations.Create or HelperOperations.Rebuild)
        {
            var rebuild = request.Operation == HelperOperations.Rebuild;
            if (request.Create is null
                || request.UnitName is not null
                || (!rebuild && request.UnitNames is not null)
                || (rebuild && request.UnitNames is null)
                || request.ArchiveDirectory is not null)
                throw new ArgumentException("Create and rebuild requests must contain only their mount payload.");
            if (rebuild && !request.Create.OverwriteExisting)
                throw new ArgumentException("Rebuild requests must allow overwriting the managed unit files.");
            if (rebuild) ValidateUnitNames(request.UnitNames!);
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

        if (HelperOperations.IsDelete(request.Operation))
        {
            if (request.Create is not null
                || request.UnitName is not null
                || request.StagingDirectory is not null
                || request.UnitNames is null
                || string.IsNullOrWhiteSpace(request.ArchiveDirectory))
                throw new ArgumentException("Delete requests must contain unit names and an archive directory only.");

            ValidateUnitNames(request.UnitNames);
            ValidateArchiveDirectory(request.ArchiveDirectory);
            return;
        }

        if (!HelperOperations.IsUnitAction(request.Operation)
            || request.Create is not null
            || request.StagingDirectory is not null
            || request.ArchiveDirectory is not null)
            throw new ArgumentException("Unsupported or malformed helper request.");

        if (request.UnitName is not null && request.UnitNames is not null)
            throw new ArgumentException("Specify either UnitName or UnitNames, not both.");

        ValidateUnitNames(request.UnitNames ?? (request.UnitName is null ? Array.Empty<string>() : [request.UnitName]));
    }

    private static void ValidateUnitNames(IReadOnlyList<string> unitNames)
    {
        if (unitNames.Count is 0 or > 16)
            throw new ArgumentException("Unit action requests must contain between one and sixteen unit names.");

        foreach (var unitName in unitNames)
        {
            if (!MountValidation.IsValidUnitName(unitName, "mount")
                && !MountValidation.IsValidUnitName(unitName, "automount"))
                throw new ArgumentException("Invalid unit name.");
        }
    }

    private static IReadOnlyDictionary<string, string> ReadManagedUnitContents(IReadOnlyList<string> unitNames)
    {
        var contents = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var unitName in unitNames)
        {
            var destination = GetUnitDestination(unitName);
            var file = new FileInfo(destination);
            if (!file.Exists || file.LinkTarget is not null || Directory.Exists(destination))
                throw new IOException($"Managed unit file '{destination}' is missing or unsafe.");

            var content = File.ReadAllText(destination);
            if (!content.Contains(ManagedMarker, StringComparison.Ordinal))
                throw new UnauthorizedAccessException($"Refusing to delete unmanaged unit file '{destination}'.");

            contents.Add(unitName, content);
        }

        return contents;
    }

    private async Task EnsureUnitsInactiveAsync(IReadOnlyList<string> unitNames, CancellationToken ct)
    {
        foreach (var unitName in unitNames)
        {
            var result = await runner.RunAsync(
                "systemctl",
                ["show", unitName, "--property=ActiveState", "--value"],
                ct);
            if (result.ExitCode != 0)
                throw new InvalidOperationException($"Unable to verify that {unitName} stopped: {result.Error.Trim()}");
            if (string.Equals(result.Output.Trim(), "active", StringComparison.Ordinal))
                throw new IOException($"Unit '{unitName}' is still active.");
        }
    }

    private static bool IsAutomountUnit(string unitName) =>
        unitName.EndsWith(".automount", StringComparison.Ordinal);

    private static string ValidateArchiveDirectory(string path)
    {
        if (!Path.IsPathFullyQualified(path))
            throw new ArgumentException("The archive directory must be an absolute path.");

        var fullPath = Path.GetFullPath(path);
        var directory = new DirectoryInfo(fullPath);
        var deleted = directory.Parent;
        var root = deleted?.Parent;
        if (deleted is null
            || root is null
            || !string.Equals(deleted.Name, "deleted", StringComparison.Ordinal)
            || !string.Equals(root.Name, ".nfs-mount-manager", StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Delete archives must be below ~/.nfs-mount-manager/deleted.");

        foreach (var existing in new[] { directory, deleted, root })
        {
            if (existing.Exists && existing.LinkTarget is not null)
                throw new UnauthorizedAccessException($"Refusing to use symlinked archive directory '{existing.FullName}'.");
        }

        return fullPath;
    }

    private static void ArchiveUnitFiles(
        string archiveDirectory,
        IReadOnlyDictionary<string, string> unitContents)
    {
        var fullPath = ValidateArchiveDirectory(archiveDirectory);
        var directory = new DirectoryInfo(fullPath);
        if (directory.Exists && directory.EnumerateFileSystemInfos().Any())
            throw new IOException($"Archive directory '{fullPath}' is not empty.");

        directory.Create();
        if (directory.LinkTarget is not null)
            throw new UnauthorizedAccessException($"Refusing to use symlinked archive directory '{fullPath}'.");
        if (OperatingSystem.IsLinux())
            File.SetUnixFileMode(
                fullPath,
                UnixFileMode.UserRead
                | UnixFileMode.UserWrite
                | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead
                | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead
                | UnixFileMode.OtherExecute);

        foreach (var (unitName, content) in unitContents)
        {
            var destination = Path.Combine(fullPath, unitName);
            var temporary = $"{destination}.tmp-{Guid.NewGuid():N}";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
                {
                    writer.Write(content);
                    writer.Flush();
                    stream.Flush(flushToDisk: true);
                }

                if (OperatingSystem.IsLinux())
                    File.SetUnixFileMode(
                        temporary,
                        UnixFileMode.UserRead
                        | UnixFileMode.UserWrite
                        | UnixFileMode.GroupRead
                        | UnixFileMode.OtherRead);
                File.Move(temporary, destination);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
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

    private static void ValidateRebuildUnitSet(MountPlan plan, IReadOnlyList<string> expectedUnitNames)
    {
        var plannedUnitNames = plan.Units
            .Select(unit => unit.Name)
            .ToHashSet(StringComparer.Ordinal);
        var requestedUnitNames = expectedUnitNames.ToHashSet(StringComparer.Ordinal);
        if (!plannedUnitNames.SetEquals(requestedUnitNames))
            throw new InvalidDataException("The rebuild unit set does not match the existing mount.");

        foreach (var unitName in requestedUnitNames)
        {
            var destination = GetUnitDestination(unitName);
            var file = new FileInfo(destination);
            if (!file.Exists || file.LinkTarget is not null || Directory.Exists(destination))
                throw new IOException($"Managed unit file '{destination}' is missing or unsafe.");

            if (!File.ReadAllText(destination).Contains(ManagedMarker, StringComparison.Ordinal))
                throw new UnauthorizedAccessException($"Refusing to rebuild unmanaged unit file '{destination}'.");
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
            || !string.Equals(parent.Name, ".nfs-mount-manager", StringComparison.Ordinal)
            || parent.LinkTarget is not null)
            throw new UnauthorizedAccessException("The staging directory must be below ~/.nfs-mount-manager.");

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

        return new(destination, true, File.ReadAllText(destination));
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
                    AtomicWrite(change.Destination, change.OriginalContent!);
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

    private static void RestoreUnitFiles(IReadOnlyDictionary<string, string> unitContents)
    {
        foreach (var (unitName, content) in unitContents)
        {
            try
            {
                AtomicWrite(GetUnitDestination(unitName), content);
            }
            catch
            {
                // Preserve the original deletion failure; recovery remains best effort.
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

    private async Task RunCheckedAsync(
        string file,
        IEnumerable<string> args,
        string step,
        CancellationToken ct)
    {
        var result = await runner.RunAsync(file, args, ct);
        if (result.ExitCode == 0) return;

        var message = string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error;
        throw new InvalidOperationException($"{step} failed: {message.Trim()}");
    }

    private sealed record UnitFileChange(string Destination, bool Existed, string? OriginalContent);
}
