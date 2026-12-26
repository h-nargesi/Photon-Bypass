using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PhotonBypass.Domain.Plan.Entity;

/// <summary>
/// The materialized read model of the sequential timeline (Docs/50 §3): exactly one row per
/// VPN account. <see cref="Id"/> IS the <c>VpnAccount</c> id — the <c>PlanState</c> view
/// convention. Phase 4 (shadow): no decision path reads it; the hourly materializer computes
/// it through the timeline engine and logs every divergence against the decision source.
/// </summary>
[Table("AccountEntitlement")]
public class AccountEntitlementEntity : IBaseEntity
{
    /// <summary>The VPN account id — the row key, never an identity.</summary>
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; set; }

    /// <summary>The head grant (the latest renewal of the legacy cohort, Docs/50 D11); NULL = no usable grant.</summary>
    public int? CurrentGrantId { get; set; }

    /// <summary>The current grant's effective end; NULL = unlimited time axis (Docs/29).</summary>
    public DateTime? EffectiveExpiry { get; set; }

    /// <summary>The current grant's remaining traffic; NULL = unlimited (Docs/29).</summary>
    public long? EffectiveTrafficLeft { get; set; }

    public byte? Connections { get; set; }

    /// <summary>Renewal.RateLimitInMeg shape (TINYINT in SQL, int? in C#).</summary>
    public int? Bandwidth { get; set; }

    /// <summary>The grants queued behind the current one (Docs/50 D3).</summary>
    public int QueuedCount { get; set; }

    /// <summary>The queued grants' total days; NULL = a queued grant's time axis is unlimited.</summary>
    public int? QueuedDays { get; set; }

    /// <summary>The queued grants' total traffic; NULL = a queued grant's traffic axis is unlimited.</summary>
    public long? QueuedTrafficBytes { get; set; }

    /// <summary>The end of the whole queue as an upper bound (Docs/50 D3); NULL = unbounded.</summary>
    public DateTime? TailEndAt { get; set; }

    /// <summary>The traffic left in the whole queue; NULL = unbounded.</summary>
    public long? TailTrafficLeft { get; set; }

    /// <summary>Increments on every change — the versioned idempotent apply of the phase-7 reconciler (Docs/50 §3).</summary>
    public int Version { get; set; }

    public DateTime Created { get; init; } = DateTime.Now;

    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}
