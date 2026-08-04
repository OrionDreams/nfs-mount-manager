namespace NFSMountManager.Infrastructure;

public static class HelperPathResolver
{
    public const string EnvironmentVariableName = "NFSMOUNTMANAGER_HELPER_PATH";
    public const string HelperFileName = "nfsmountmanager-helper";

    public static string Resolve() => Resolve(
        Environment.GetEnvironmentVariable(EnvironmentVariableName),
        Environment.CurrentDirectory);

    public static string Resolve(string? configuredPath, string currentDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currentDirectory);

        if (IsFile(configuredPath)) return Path.GetFullPath(configuredPath!);

        var currentDirectoryPath = Path.Combine(currentDirectory, HelperFileName);
        return Path.GetFullPath(currentDirectoryPath);
    }

    private static bool IsFile(string? path) =>
        !string.IsNullOrWhiteSpace(path) && File.Exists(path);
}
