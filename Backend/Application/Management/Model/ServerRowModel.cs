using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.Tools;
using System.Text.Json.Serialization;
using OperatingSystem = PhotonBypass.Domain.Servers.Types.OperatingSystem;

namespace PhotonBypass.Application.Management.Model;

/// <summary>
/// API row of the admin server list (Docs/20 phase 5, D8). Scalar fields plus
/// the <see cref="HasConfig"/> flag and the transport — the stored
/// configuration itself is never exposed (write-without-read).
/// </summary>
public class ServerRowModel
{
    public int Id { get; set; }

    public bool IsActive { get; set; }

    public int RealmId { get; set; }

    public string? Realm { get; set; }

    public string IpAddress { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string DomainName { get; set; } = null!;

    /// <summary>30-day sellable traffic in bytes (Docs/24 D1); the admin form converts to/from binary gigabytes.</summary>
    public long CapacityBytes { get; set; }

    /// <summary>Optional hard client-count cap (x-ui capacity gate, T4). Null = gate off.</summary>
    public int? MaxClients { get; set; }

    public OperatingSystem OsType { get; set; }

    public ServerFeature Features { get; set; }

    /// <summary>Whether a config is stored — the payload itself never leaves the server.</summary>
    public bool HasConfig { get; set; }

    /// <summary>
    /// The transport of the stored config as its name (<c>"Direct"</c> /
    /// <c>"SshTunnel"</c>); it lives inside the config, which the list never
    /// carries, so the edit modal reads it from here.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ServerTransport Transport { get; set; }

    [JsonConverter(typeof(UnixTimestampConverter))]
    public DateTime Created { get; set; }

    public string CreatedTitle { get; set; } = null!;
}
