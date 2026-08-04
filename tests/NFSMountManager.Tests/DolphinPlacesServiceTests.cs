using System.Xml.Linq;
using NFSMountManager.Infrastructure;
using Xunit;

namespace NFSMountManager.Tests;

public sealed class DolphinPlacesServiceTests
{
    [Fact]
    public async Task Creates_places_file_and_encodes_mount_path()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var service = new DolphinPlacesService(directory);

            var result = await service.AddAsync("/mnt/Team Files", "Team & Files");

            Assert.True(result.Added);
            var document = XDocument.Load(Path.Combine(directory, "user-places.xbel"));
            var bookmark = document.Root!.Elements("bookmark").Single();
            Assert.Equal("file:///mnt/Team%20Files", bookmark.Attribute("href")?.Value);
            Assert.Equal("Team & Files", bookmark.Attribute("title")?.Value);
            Assert.Equal("Team & Files", bookmark.Element("title")?.Value);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Preserves_existing_entries_and_does_not_duplicate_a_mount()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var placesPath = Path.Combine(directory, "user-places.xbel");
            await File.WriteAllTextAsync(
                placesPath,
                """
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE xbel>
                <xbel version="1.0">
                  <info><metadata owner="http://www.kde.org" /></info>
                  <bookmark href="file:///home/user" title="Home"><title>Home</title></bookmark>
                  <bookmark href="file:///mnt/existing" title="Existing"><title>Existing</title></bookmark>
                </xbel>
                """);
            var service = new DolphinPlacesService(directory);

            var result = await service.AddAsync("/mnt/share", "Share");

            Assert.True(result.Added);
            var document = XDocument.Load(placesPath);
            var bookmarks = document.Root!.Elements("bookmark").ToArray();
            Assert.Equal(3, bookmarks.Length);
            Assert.Equal("Home", document.Root.Elements("bookmark").First().Element("title")?.Value);
            Assert.Equal("Share", bookmarks[^1].Element("title")?.Value);
            Assert.Equal("info", document.Root.Elements().First().Name.LocalName);

            var duplicate = await service.AddAsync("/mnt/share/", "Different title");
            Assert.False(duplicate.Added);
            Assert.Equal(3, document.Root.Elements("bookmark").Count());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Rejects_relative_or_control_character_paths()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var service = new DolphinPlacesService(directory);

            await Assert.ThrowsAsync<ArgumentException>(() => service.AddAsync("mnt/share", "Share"));
            await Assert.ThrowsAsync<ArgumentException>(() => service.AddAsync("/mnt/share\n", "Share"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"nfsmountmanager-places-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
