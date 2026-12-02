using PhotonBypass.Domain.Servers.JsonType;

namespace PhotonBypass.Application.Management.Model;

/// <summary>
/// Body of <c>set-config</c> (Docs/20 D3): the whole config of an existing
/// row. An untouched mask keeps the stored secret; the private key is never
/// part of it — an inline <c>sshConfig.privateKey</c> is refused.
/// </summary>
public class SetServerConfigModel
{
    public int Id { get; set; }

    public ServerConfiguration? Config { get; set; }
}
