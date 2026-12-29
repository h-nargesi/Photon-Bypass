using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PhotonBypass.Domain.Outbox.Model;

namespace PhotonBypass.Domain.Outbox.Entity;

/// <summary>
/// The per-attempt audit row of an outbox work item (Docs/52 §9, Docs/56 D6):
/// one row per attempt outcome, kept across runs — reactivation starts the
/// next run and the earlier history stays.
/// </summary>
[Table("OutboxAttempt")]
public class OutboxAttemptEntity : IBaseEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public int OutboxId { get; set; }

    public int Run { get; set; }

    /// <summary>1-based attempt number within the run — the claim's fencing token.</summary>
    public byte Attempt { get; set; }

    public OutboxAttemptOutcome Outcome { get; set; }

    public string? Reason { get; set; }

    public DateTime At { get; set; }

    public DateTime Created { get; init; } = DateTime.Now;
}
