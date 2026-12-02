using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.JsonType;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Tools;
using Serilog;

namespace PhotonBypass.Infra.Services;

/// <summary>
/// The file-backed server configuration store (Docs/20 D7–D9, D12): one
/// <c>&lt;id&gt;.config</c> and one <c>&lt;id&gt;.key</c> per server in a
/// folder outside the web root — <see cref="ServerConfigOptions.Path"/>, or
/// <c>config</c> beside the vhost's <c>private</c> folder. The files are
/// plain text: the folder's ACL is the operator's (Docs/19 §5) and a hand
/// edit is read as written. A write goes through a sibling temp file and an
/// atomic replace; the texts are cached by (write time, length); the private
/// key never enters a config file (D5) and is read back only from its own
/// file — an inline one in a hand-edited config counts only while no key
/// file exists. Every instance returns a fresh object.
/// </summary>
public sealed class ServerConfigFileStore : IServerConfigStore
{
    public const string ConfigExtension = ".config";

    public const string KeyExtension = ".key";

    /// <summary>The default web root of a host that never calls <c>UseWebRoot</c> (this one): <c>wwwroot</c> under the content root.</summary>
    public const string WebRootFolderName = "wwwroot";

    private readonly ConcurrentDictionary<string, CachedText> cache = new();

    public ServerConfigFileStore(IOptions<ServerConfigOptions> options, IHostEnvironment environment)
    {
        Directory = ResolveDirectory(options.Value.Path, environment.ContentRootPath);

        // created here, not on first use: a wrong ACL stops the host at startup instead of at its first save
        System.IO.Directory.CreateDirectory(Directory);
    }

    /// <summary>The resolved folder of the files.</summary>
    public string Directory { get; }

    public string ConfigPath(int id) => Path.Combine(Directory, id + ConfigExtension);

    public string KeyPath(int id) => Path.Combine(Directory, id + KeyExtension);

    public async Task<ServerConfiguration?> ReadAsync(int id)
    {
        var text = await ReadTextAsync(ConfigPath(id));

        if (text == null) return null;

        ServerConfiguration? config;

        try
        {
            config = JsonSerializer.Deserialize<ServerConfiguration>(text, ServerConfigJson.Read);
        }
        catch (JsonException ex)
        {
            // Docs/20 D6: an unreadable file counts as none — the admin re-enters it
            Log.Warning("Server config file {0} is not a valid config: {1}", ConfigPath(id), ex.Message);
            return null;
        }

        if (config == null) return null;

        var key = await ReadTextAsync(KeyPath(id));

        if (!string.IsNullOrWhiteSpace(key))
        {
            // the key file wins over an inline one: the key has exactly one home (D5)
            config.SshConfig ??= new SshConfig();
            config.SshConfig.PrivateKey = key.Trim();
        }

        return config;
    }

    public Task WriteAsync(int id, ServerConfiguration config) =>
        WriteTextAsync(ConfigPath(id), JsonSerializer.Serialize(ServerConfigMask.WithoutKey(config), ServerConfigJson.Write));

    public async Task WriteKeyAsync(int id, string? privateKey)
    {
        var path = KeyPath(id);

        if (string.IsNullOrWhiteSpace(privateKey))
        {
            if (File.Exists(path)) File.Delete(path);

            cache.TryRemove(path, out _);
            return;
        }

        await WriteTextAsync(path, privateKey.Trim());
    }

    public async Task<string?> ReadKeyAsync(int id)
    {
        var key = await ReadTextAsync(KeyPath(id));

        return string.IsNullOrWhiteSpace(key) ? null : key.Trim();
    }

    public bool HasSshKey(int id) => File.Exists(KeyPath(id));

    public bool Exists(int id) => File.Exists(ConfigPath(id));

    /// <summary>
    /// The folder of the files: <see cref="ServerConfigOptions.Path"/> when
    /// set (relative to the content root), otherwise <c>config</c> beside the
    /// vhost's <c>private</c> folder. A folder inside the served tree — the
    /// content root (<c>httpdocs</c> on Plesk) or the web root — is refused,
    /// the files hold server credentials; so is a missing default.
    /// </summary>
    public static string ResolveDirectory(string? configured, string contentRoot)
    {
        string directory;

        if (!string.IsNullOrWhiteSpace(configured))
        {
            directory = Path.GetFullPath(configured, contentRoot);
        }
        else if (VhostPaths.ResolvePrivateDirectory(contentRoot) is { } privateDirectory)
        {
            directory = Path.Combine(Path.GetDirectoryName(privateDirectory)!, "config");
        }
        else
        {
            throw new InvalidOperationException(
                $"The server configuration folder was not found: no 'private' folder next to the content root " +
                $"({string.Join(" or ", VhostPaths.PrivateDirectoryCandidates)}). " +
                "Set 'ServerConfigOptions:Path' to a folder outside the web root (Docs/20 D9).");
        }

        var served = new[]
        {
            Path.GetFullPath(contentRoot),
            Path.GetFullPath(Path.Combine(contentRoot, WebRootFolderName)),
        };

        if (served.Any(root => IsInside(root, directory)))
        {
            throw new InvalidOperationException(
                $"The server configuration folder '{directory}' is inside the served tree (the content root " +
                $"'{served[0]}' or its '{WebRootFolderName}'): the files hold server credentials and must not be servable. " +
                "Set 'ServerConfigOptions:Path' to a folder outside it (Docs/20 D9).");
        }

        return directory;
    }

    private static bool IsInside(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);

        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith("..", StringComparison.Ordinal);
    }

    private async Task<string?> ReadTextAsync(string path)
    {
        try
        {
            var info = new FileInfo(path);

            if (!info.Exists) return null;

            var stamp = new FileStamp(info.LastWriteTimeUtc, info.Length);

            if (cache.TryGetValue(path, out var hit) && hit.Stamp == stamp) return hit.Text;

            var text = await File.ReadAllTextAsync(path);

            cache[path] = new CachedText(stamp, text);

            return text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // replaced or removed between the lookup and the read, or locked: counts as absent this time
            Log.Warning("Server config file {0} could not be read: {1}", path, ex.Message);
            return null;
        }
    }

    private async Task WriteTextAsync(string path, string text)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            await File.WriteAllTextAsync(temp, text);

            if (!System.OperatingSystem.IsWindows())
            {
                // credentials on disk: readable by the service account only; the folder's ACL stays the operator's
                File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(temp);
            }
            catch
            {
                // nothing more to report: the original failure is the one to surface
            }

            throw;
        }

        cache.TryRemove(path, out _);
    }

    private readonly record struct FileStamp(DateTime WrittenUtc, long Length);

    private sealed record CachedText(FileStamp Stamp, string Text);
}
