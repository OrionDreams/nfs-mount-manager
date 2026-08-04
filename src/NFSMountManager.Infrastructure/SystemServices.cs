using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using NFSMountManager.Application;
using NFSMountManager.Domain;

namespace NFSMountManager.Infrastructure;

public sealed class SystemdEscaper(IProcessRunner runner) : ISystemdEscaper
{
    public async Task<string> EscapeAsync(string path, string suffix, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!MountValidation.IsSafeMountPath(path))
            throw new ArgumentException("Mount paths must be absolute paths below /mnt.", nameof(path));
        if (suffix is not ("mount" or "automount"))
            throw new ArgumentException("Only mount and automount unit names are supported.", nameof(suffix));

        var r = await runner.RunAsync("systemd-escape", ["--path", $"--suffix={suffix}", path], ct);
        if (r.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(r.Error) ? r.Output.Trim() : r.Error.Trim());

        var unitName = r.Output.Trim();
        if (!MountValidation.IsValidUnitName(unitName, suffix))
            throw new InvalidOperationException("systemd-escape returned an invalid unit name.");
        return unitName;
    }
}

public sealed class IdentityService(IProcessRunner runner) : IIdentityService
{
    public async Task<(uint Uid,uint Gid)> GetCurrentIdentityAsync(CancellationToken ct=default)
    {
        var uid = await ReadUnsignedAsync("id", ["-u"], "local UID", ct);
        var gid = await ReadUnsignedAsync("id", ["-g"], "local GID", ct);
        return (uid, gid);
    }

    public async Task<RemoteIdentitySuggestion?> SuggestRemoteIdentityAsync(string remote, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(remote) || remote.Any(char.IsControl)) return null;

        var find = await runner.RunAsync("findmnt", ["-rn", "-S", remote, "-o", "TARGET"], ct);
        var target = find.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(target)) return null;
        var stat = await runner.RunAsync("stat", ["-c", "%u:%g", target], ct);
        if (stat.ExitCode != 0) return null;
        var parts = stat.Output.Trim().Split(':');
        if (parts.Length != 2
            || !uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var uid)
            || !uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var gid))
            return null;

        return new(uid, gid, target,
            "Detected from the export root of an existing mount. Files inside the export may use other IDs; verify before creating the mapping.");
    }

    private async Task<uint> ReadUnsignedAsync(string file, IEnumerable<string> args, string label, CancellationToken ct)
    {
        var result = await runner.RunAsync(file, args, ct);
        if (result.ExitCode != 0 || !uint.TryParse(result.Output.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            throw new InvalidOperationException($"Unable to determine {label}.");
        return value;
    }
}

public sealed class SettingsService : ISettingsService
{
    private static string PathName => ResolvePath();

    public async Task<AppSettings> LoadAsync(CancellationToken ct = default)
    {
        if (!File.Exists(PathName)) return new();

        try
        {
            var text = await File.ReadAllTextAsync(PathName, ct);
            var model = ParseConfig(text);
            var settings = new AppSettings(
                model.GetValueOrDefault("raw_mount_root") ?? "/mnt/.raw",
                model.GetValueOrDefault("visible_mount_root") ?? "/mnt",
                model.TryGetValue("timeout_idle_seconds", out var timeout) ? ParseTimeout(timeout) : 300);
            var errors = MountValidation.ValidateSettings(settings);
            if (errors.Count != 0) throw new InvalidDataException(string.Join(Environment.NewLine, errors));
            return settings;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"Unable to load settings from {PathName}.", ex);
        }
    }

    public async Task SaveAsync(AppSettings s, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(s);
        var errors = MountValidation.ValidateSettings(s);
        if (errors.Count != 0) throw new ArgumentException(string.Join(Environment.NewLine, errors));

        var directory = Path.GetDirectoryName(PathName)!;
        Directory.CreateDirectory(directory);
        SetUnixMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var text = $"""
raw_mount_root = {QuoteTomlString(s.RawMountRoot)}
visible_mount_root = {QuoteTomlString(s.VisibleMountRoot)}
timeout_idle_seconds = {s.TimeoutIdleSeconds.ToString(CultureInfo.InvariantCulture)}
""";
        var temporaryPath = $"{PathName}.tmp-{Guid.NewGuid():N}";
        try
        {
            await File.WriteAllTextAsync(temporaryPath, text, Encoding.UTF8, ct);
            SetUnixMode(temporaryPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temporaryPath, PathName, true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private static string ResolvePath()
    {
        var configRoot = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrWhiteSpace(configRoot) || !Path.IsPathFullyQualified(configRoot))
        {
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            configRoot = Path.Combine(userProfile, ".config");
        }

        return Path.Combine(configRoot, "NFSMountManager", "config.toml");
    }

    private static Dictionary<string, string> ParseConfig(string text)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;

            var separator = line.IndexOf('=');
            if (separator <= 0) throw new FormatException("Each setting must use key = value syntax.");

            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (key is not ("raw_mount_root" or "visible_mount_root" or "timeout_idle_seconds"))
                throw new FormatException($"Unknown setting '{key}'.");
            if (!values.TryAdd(key, value)) throw new FormatException($"Duplicate setting '{key}'.");

            if (key != "timeout_idle_seconds") values[key] = ParseTomlString(value);
        }

        return values;
    }

    private static int ParseTimeout(string value)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var timeout))
            throw new FormatException("timeout_idle_seconds must be an integer.");
        return timeout;
    }

    private static string ParseTomlString(string value)
    {
        if (value.Length < 2 || value[0] != '"' || value[^1] != '"')
            throw new FormatException("Path settings must be double-quoted strings.");

        var builder = new StringBuilder(value.Length - 2);
        for (var index = 1; index < value.Length - 1; index++)
        {
            var character = value[index];
            if (character != '\\')
            {
                builder.Append(character);
                continue;
            }

            if (++index >= value.Length - 1) throw new FormatException("Invalid escape sequence in setting.");
            builder.Append(value[index] switch
            {
                '\\' => '\\',
                '"' => '"',
                'n' => '\n',
                'r' => '\r',
                't' => '\t',
                _ => throw new FormatException("Invalid escape sequence in setting.")
            });
        }

        return builder.ToString();
    }

    private static string QuoteTomlString(string value) =>
        $"\"{value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";

    private static void SetUnixMode(string path, UnixFileMode mode)
    {
        if (OperatingSystem.IsLinux()) File.SetUnixFileMode(path, mode);
    }
}

public sealed class DolphinPlacesService : IDolphinPlacesService
{
    private const string PlacesFileName = "user-places.xbel";
    private static readonly XNamespace BookmarkNamespace = "http://www.freedesktop.org/standards/desktop-bookmarks";
    private static readonly XNamespace KdeNamespace = "http://www.kde.org/kde-filesystem";

    private readonly string placesPath;
    private readonly SemaphoreSlim gate = new(1, 1);

    public DolphinPlacesService(string? dataDirectory = null)
    {
        dataDirectory ??= ResolveDataDirectory();
        if (!Path.IsPathFullyQualified(dataDirectory))
            throw new ArgumentException("The Dolphin data directory must be an absolute path.", nameof(dataDirectory));

        placesPath = Path.Combine(dataDirectory, PlacesFileName);
    }

    public async Task<DolphinPlacesResult> AddAsync(string path, string title, CancellationToken ct = default)
    {
        var normalizedPath = ValidatePath(path);
        if (string.IsNullOrWhiteSpace(title) || title.Any(char.IsControl))
            throw new ArgumentException("A non-empty title without control characters is required.", nameof(title));

        await gate.WaitAsync(ct);
        try
        {
            var document = LoadOrCreateDocument();
            var root = document.Root ?? throw new InvalidDataException($"Dolphin Places file '{placesPath}' has no root element.");
            var href = new Uri(normalizedPath, UriKind.Absolute).AbsoluteUri;
            if (root.Descendants().Any(element =>
                    string.Equals(element.Name.LocalName, "bookmark", StringComparison.Ordinal)
                    && IsSameLocalPath(element.Attribute("href")?.Value, normalizedPath)))
            {
                return new(false);
            }

            var bookmark = CreateBookmark(root.Name.Namespace, href, title);
            var lastBookmark = root.Elements().LastOrDefault(element =>
                string.Equals(element.Name.LocalName, "bookmark", StringComparison.Ordinal));
            if (lastBookmark is null)
                root.Add(bookmark);
            else
                lastBookmark.AddAfterSelf(bookmark);

            await SaveDocumentAsync(document, ct);
            return new(true);
        }
        finally
        {
            gate.Release();
        }
    }

    private XDocument LoadOrCreateDocument()
    {
        if (File.Exists(placesPath))
            return XDocument.Load(placesPath, LoadOptions.PreserveWhitespace);

        return new XDocument(
            new XDeclaration("1.0", "UTF-8", null),
            new XElement(
                "xbel",
                new XAttribute("version", "1.0"),
                new XAttribute(XNamespace.Xmlns + "bookmark", BookmarkNamespace),
                new XAttribute(XNamespace.Xmlns + "kde", KdeNamespace)));
    }

    private static XElement CreateBookmark(XNamespace rootNamespace, string href, string title) =>
        new(
            rootNamespace + "bookmark",
            new XAttribute("href", href),
            new XAttribute("icon", "folder"),
            new XAttribute("title", title),
            new XElement(rootNamespace + "title", title));

    private async Task SaveDocumentAsync(XDocument document, CancellationToken ct)
    {
        var directory = Path.GetDirectoryName(placesPath)
            ?? throw new InvalidOperationException("Unable to determine the Dolphin data directory.");
        Directory.CreateDirectory(directory);

        var temporaryPath = $"{placesPath}.tmp-{Guid.NewGuid():N}";
        try
        {
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                4096,
                FileOptions.Asynchronous))
            {
                await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                document.Save(writer, SaveOptions.None);
                await writer.FlushAsync(ct);
            }

            File.Move(temporaryPath, placesPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private static string ResolveDataDirectory()
    {
        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (!string.IsNullOrWhiteSpace(dataHome) && Path.IsPathFullyQualified(dataHome))
            return dataHome;

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(userProfile) || !Path.IsPathFullyQualified(userProfile))
            throw new InvalidOperationException("Unable to determine the current user's home directory.");

        return Path.Combine(userProfile, ".local", "share");
    }

    private static string ValidatePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Any(char.IsControl) || !Path.IsPathFullyQualified(path))
            throw new ArgumentException("The Dolphin Places path must be an absolute path without control characters.", nameof(path));

        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (ArgumentException ex)
        {
            throw new ArgumentException("The Dolphin Places path is invalid.", nameof(path), ex);
        }
    }

    private static bool IsSameLocalPath(string? href, string expectedPath)
    {
        if (!Uri.TryCreate(href, UriKind.Absolute, out var uri) || !uri.IsFile)
            return false;

        try
        {
            var existingPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(uri.LocalPath));
            return string.Equals(existingPath, expectedPath, StringComparison.Ordinal);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}

public sealed class PrivilegedHelperClient(IProcessRunner runner) : IPrivilegedHelperClient
{
    public async Task<HelperResponse> ExecuteAsync(HelperRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var json = JsonSerializer.Serialize(request, HelperJsonContext.Default.HelperRequest);
        var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        var helperPath = HelperPathResolver.Resolve();
        if (!File.Exists(helperPath))
        {
            return new(
                false,
                $"Helper executable was not found at '{helperPath}'. Set {HelperPathResolver.EnvironmentVariableName} to its path.");
        }

        var result = await runner.RunAsync("pkexec", [helperPath, payload], ct);
        var response = TryDeserializeResponse(result.Output);
        if (response is not null)
        {
            return result.ExitCode == 0 || !response.Success
                ? response
                : new(false, response.Message, response.Details);
        }

        if (result.ExitCode != 0)
            return new(false, string.IsNullOrWhiteSpace(result.Error) ? result.Output.Trim() : result.Error.Trim());

        return new(false, "Invalid helper response.");
    }

    private static HelperResponse? TryDeserializeResponse(string output)
    {
        try
        {
            return JsonSerializer.Deserialize(output, HelperJsonContext.Default.HelperResponse);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
