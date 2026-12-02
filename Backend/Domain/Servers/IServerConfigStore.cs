using PhotonBypass.Domain.Servers.JsonType;

namespace PhotonBypass.Domain.Servers;

/// <summary>
/// The server configurations as files (Docs/20 D7–D9): one JSON config per
/// server and, beside it, its SSH private key. Nothing else reads or writes
/// them — the application goes through this store, the repository hydrates
/// <see cref="Entity.ServerEntity.Config"/> from it, and the legacy
/// <c>Server.Config</c> column is only read by the one-time migration (D10).
/// </summary>
public interface IServerConfigStore
{
    /// <summary>
    /// The config of a server with its private key reassembled, or null when
    /// none is stored or the file cannot be read.
    /// </summary>
    Task<ServerConfiguration?> ReadAsync(int id);

    /// <summary>Writes the config; its private key is left to <see cref="WriteKeyAsync"/> and never enters the file.</summary>
    Task WriteAsync(int id, ServerConfiguration config);

    /// <summary>Stores the private key; null or blank removes it.</summary>
    Task WriteKeyAsync(int id, string? privateKey);

    /// <summary>
    /// The stored private key on its own, or null — the key has its own file
    /// and may be stored before the row has a config at all (it is uploaded first).
    /// </summary>
    Task<string?> ReadKeyAsync(int id);

    /// <summary>Whether a private key is stored for the server.</summary>
    bool HasSshKey(int id);

    /// <summary>Whether a config file is stored for the server (readable or not).</summary>
    bool Exists(int id);
}
