using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PhotonBypass.Domain.Outbox.Model;

namespace PhotonBypass.Domain.Outbox.Entity;

/// <summary>
/// One transactional-outbox work item (Docs/52 §9, Docs/56 D6): the durable
/// record that an external server operation is owed. The unique work key is
/// (<see cref="Kind"/>, <see cref="SourceId"/>, <see cref="DestinationId"/>);
/// there is no payload — the effect handler reads live domain state at apply
/// time. Enqueued inside the caller's transaction; applied after commit.
/// </summary>
[Table("Outbox")]
public class OutboxEntity : IBaseEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public OutboxEffectKind Kind { get; set; }

    /// <summary>The durable source of the effect (for a grant: the renewal id).</summary>
    public int SourceId { get; set; }

    /// <summary>The destination the effect targets (for a grant: the VPN account id).</summary>
    public int DestinationId { get; set; }

    public OutboxStatus Status { get; set; } = OutboxStatus.Pending;

    /// <summary>1-based run number; reactivation (Continue) starts the next run.</summary>
    public int Run { get; set; } = 1;

    /// <summary>Attempts of the current run — the three-attempt limit's counter.</summary>
    public byte Attempts { get; set; }

    /// <summary>
    /// Retry time while <see cref="OutboxStatus.Pending"/> (NULL = due now);
    /// the claim lease deadline while <see cref="OutboxStatus.Running"/> — an
    /// expired lease is reclaimed, which counts as the dead claim's attempt.
    /// </summary>
    public DateTime? NextDueAt { get; set; }

    /// <summary>Stamped once application is confirmed on the required destinations.</summary>
    public DateTime? AppliedAt { get; set; }

    /// <summary>Terminal failure or close reason; empty while the item is open.</summary>
    public string? Reason { get; set; }

    public DateTime Created { get; init; } = DateTime.Now;

    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}
