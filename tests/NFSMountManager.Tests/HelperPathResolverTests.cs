using NFSMountManager.Infrastructure;
using Xunit;

namespace NFSMountManager.Tests;

public sealed class HelperPathResolverTests
{
    [Fact]
    public void Uses_existing_configured_helper_path()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var configuredPath = Path.Combine(directory, "configured-helper");
            var fallbackPath = Path.Combine(directory, HelperPathResolver.HelperFileName);
            File.WriteAllText(configuredPath, string.Empty);
            File.WriteAllText(fallbackPath, string.Empty);

            Assert.Equal(Path.GetFullPath(configuredPath), HelperPathResolver.Resolve(configuredPath, directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Falls_back_to_helper_in_current_directory_when_configured_path_is_missing()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var fallbackPath = Path.Combine(directory, HelperPathResolver.HelperFileName);
            File.WriteAllText(fallbackPath, string.Empty);

            Assert.Equal(Path.GetFullPath(fallbackPath), HelperPathResolver.Resolve("/missing/helper", directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Returns_current_directory_candidate_when_no_helper_exists_yet()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var fallbackPath = Path.Combine(directory, HelperPathResolver.HelperFileName);

            Assert.Equal(Path.GetFullPath(fallbackPath), HelperPathResolver.Resolve(null, directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"nfsmountmanager-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
