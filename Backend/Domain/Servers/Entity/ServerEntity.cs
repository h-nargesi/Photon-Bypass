using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PhotonBypass.Domain.Servers.JsonType;
using PhotonBypass.Domain.Servers.Types;
using OperatingSystem = PhotonBypass.Domain.Servers.Types.OperatingSystem;

namespace PhotonBypass.Domain.Servers.Entity;

[Table("Server")]
public class ServerEntity : IBaseEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public bool IsActive { get; set; }

    public int RealmId { get; set; }

    public string IpAddress { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string DomainName { get; set; } = null!;

    /// <summary>30-day sellable traffic in bytes (Docs/24 D1). Realm capacity = sum over its active NAS servers.</summary>
    public long CapacityBytes { get; set; }

    /// <summary>Hard client-count cap for x-ui rows (T4, Docs/16 §3). Null/0 = gate off.</summary>
    public int? MaxClients { get; set; }

    public OperatingSystem OsType { get; set; } = 0;

    public ServerFeature Features { get; set; } = 0;

    /// <summary>
    /// Legacy carrier of the config (Docs/20 D10): NULL since the configs live
    /// as files (Docs/20 D7), read only by the one-time startup migration and
    /// written by nothing. Kept for one release so the migration can run.
    /// </summary>
    [Column("Config")]
    public string? JsonConfig { get; set; }

    /// <summary>
    /// The server's configuration, attached by the repository from the file
    /// store on every read (Docs/20 D12); null when none is stored or it
    /// cannot be read. Never persisted through the entity: writes go through
    /// <c>IServerConfigStore</c>.
    /// </summary>
    [NotMapped]
    public ServerConfiguration? Config { get; set; }

    public DateTime Created { get; init; } = DateTime.Now;
}
