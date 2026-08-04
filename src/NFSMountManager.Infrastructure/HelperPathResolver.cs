namespace NFSMountManager.Infrastructure;

public static class HelperPathResolver
{
    public const string EnvironmentVariableName = "NFS_MOUNT_MANAGER_HELPER_PATH";
    public const string LegacyEnvironmentVariableName = "NFSMOUNTMANAGER_HELPER_PATH";
    public const string HelperFileName = "nfs-mount-manager-helper";
    public const string InstalledHelperPath = "/usr/libexec/nfs-mount-manager-helper";

    public static string Resolve() => Resolve(
        Environment.GetEnvironmentVariable(EnvironmentVariableName)
            ?? Environment.GetEnvironmentVariable(LegacyEnvironmentVariableName),
        Environment.CurrentDirectory);

    public static string Resolve(string? configuredPath, string currentDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currentDirectory);

        if (IsFile(configuredPath)) return Path.GetFullPath(configuredPath!);
        if (IsFile(InstalledHelperPath)) return InstalledHelperPath;

        var currentDirectoryPath = Path.Combine(currentDirectory, HelperFileName);
        return Path.GetFullPath(currentDirectoryPath);
    }

    private static bool IsFile(string? path) =>
        !string.IsNullOrWhiteSpace(path) && File.Exists(path);
}
