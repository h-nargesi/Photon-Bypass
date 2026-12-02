using PhotonBypass.Domain.Servers.JsonType;

namespace PhotonBypass.Application.Management.Model;

/// <summary>
/// Answer of the admin config modal (Docs/20 D2–D3, D5): the stored config
/// with every secret replaced by the mask sentinel and without the SSH
/// private key. <see cref="Config"/> is null when nothing is stored or the
/// stored one is unreadable — <see cref="HasConfig"/> tells the two apart.
/// </summary>
public class ServerConfigModel
{
    public bool HasConfig { get; set; }

    /// <summary>Whether a private key is stored; the key itself is never returned.</summary>
    public bool HasSshKey { get; set; }

    public ServerConfiguration? Config { get; set; }
}
