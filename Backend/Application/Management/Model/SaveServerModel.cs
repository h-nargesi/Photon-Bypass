using PhotonBypass.Domain.Servers.JsonType;
using PhotonBypass.Domain.Servers.Types;
using OperatingSystem = PhotonBypass.Domain.Servers.Types.OperatingSystem;

namespace PhotonBypass.Application.Management.Model;

/// <summary>
/// Admin server create/update payload (Docs/20 phase 5, D8). Id = 0 means
/// create. <see cref="Config"/> is sent as plain JSON and written to the row's
/// config file through <c>IServerConfigStore</c> (Docs/20 D7); on update a null
/// config keeps the stored files untouched (write-without-read — they are never
/// read back). A config that carries the mask sentinel is merged on the stored
/// one and keeps the stored secret (Docs/20 D3); the SSH private key never
/// travels inside the config — it goes through <see cref="SshKey"/> beside it (D5).
/// </summary>
public class SaveServerModel
{
    public int Id { get; set; }

    public int RealmId { get; set; }

    public string IpAddress { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string DomainName { get; set; } = null!;

    /// <summary>30-day sellable traffic in bytes (Docs/24 D1) — 1..MaxServerCapacityBytes.</summary>
    public long CapacityBytes { get; set; }

    /// <summary>Optional hard client-count cap (x-ui capacity gate, T4). Null = gate off.</summary>
    public int? MaxClients { get; set; }

    public OperatingSystem OsType { get; set; }

    public ServerFeature Features { get; set; }

    public ServerConfiguration? Config { get; set; }

    /// <summary>
    /// The SSH private key read from the uploaded file (D5): non-null
    /// replaces the stored key (blank removes it), null keeps it. Only valid
    /// beside a <see cref="Config"/>.
    /// </summary>
    public string? SshKey { get; set; }
}
