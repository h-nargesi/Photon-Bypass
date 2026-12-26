using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PhotonBypass.Domain.Plan.Entity;

/// <summary>
/// The data-plane binding of one account (Docs/50 §3, phase 6): the x-ui counter anchor
/// (Docs/17 D6 — the cumulative counter's epoch) and its last poll time (Docs/43 D6 — the
/// freshness signal). A counter belongs to a client on one server, never to a purchase, so
/// the anchor moved here from <c>Renewal</c> (D11's anchor phase copied the existing values;
/// the renewal columns are one-release leftovers). The phase-7 reconciler adds
/// <c>ExternalId</c>/<c>AppliedVersion</c> when the versioned apply lands.
/// </summary>
[Table("DataPlaneBinding")]
public class DataPlaneBindingEntity : IBaseEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    /// <summary>One binding per account — the client identity is per account.</summary>
    public int AccountId { get; set; }

    /// <summary>The server the anchor belongs to; the realm's current x-ui server.</summary>
    public int? ServerId { get; set; }

    /// <summary>The last seen cumulative x-ui counter; NULL = the first poll charges everything.</summary>
    public long? CounterAnchor { get; set; }

    /// <summary>Docs/43 D6: the freshness signal — no new state.</summary>
    public DateTime? LastPollAt { get; set; }

    public DateTime Created { get; init; } = DateTime.Now;

    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}
