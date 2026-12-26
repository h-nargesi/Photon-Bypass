using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PhotonBypass.Domain.Plan.Entity;

[Table("Renewal")]
public class RenewalEntity : IRenewalEntity, IBaseEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    /// <summary>VPN account this renewal stacks on (Docs/22 D5); realm lives on the account.</summary>
    public int VpnAccountId { get; set; }

    public byte? SimultaneousUser { get; set; }

    public long? TrafficLimit { get; set; }

    public short? TimeLimitInDays { get; set; }

    public int? RateLimitInMeg { get; set; }

    /// <summary>Burst rate above <see cref="RateLimitInMeg"/> (Docs/37 D1); NULL = no burst.</summary>
    public int? RateLimitBurstInMeg { get; set; }

    public int WalletDebit { get; set; }

    public int? WalletCredit { get; set; }

    public string? Comment { get; set; }

    public long? LastSeenCounter { get; set; }

    public DateTime? LastPollTime { get; set; }

    public long TrafficUsed { get; set; }

    public DateTime? LastActiveTime { get; set; }

    // Stacked plan state (Docs/17 D16, amended Docs/39 D7): frozen once at
    // purchase time by PlanApplication.Renewal — the first writer; the hourly
    // activation job is the second (a FirstAuth renewal's date starts as the
    // activation deadline and is corrected once from the router end-time);
    // NULL = no limit.
    public DateTime? ExpirationDate { get; set; }

    public long? CumulativeTrafficLeft { get; set; }

    /// <summary>
    /// First-auth lifecycle (Docs/39): the time window starts at the first
    /// successful authentication — the profile carries starts-when=first-auth.
    /// </summary>
    public bool FirstAuth { get; set; }

    /// <summary>The first observed activation time; NULL = activation pending (Docs/39 D13).</summary>
    public DateTime? ActivationDate { get; set; }

    /// <summary>
    /// The row's place in the sequential queue (Docs/50 D1, phase 5): NULL = the
    /// legacy cohort (the last NULL row of an account is its head with the
    /// stacked merged limits, earlier ones are consumed — D11); a set state marks
    /// rows written by the sequential settlement, mapped with their own limits.
    /// </summary>
    public RenewalState? State { get; set; }

    /// <summary>
    /// Docs/50 D8 (phase 7): the observed start of the grant — stamped by the transition
    /// service when a queued grant reaches the head. NULL = never needed one (a head at
    /// purchase starts at <see cref="Created"/>). The timeline takes it over its
    /// prediction, so a grant promoted by a traffic boundary does not slide forward.
    /// </summary>
    public DateTime? StartAt { get; set; }

    /// <summary>
    /// Docs/50 D8: the first-auth activation deadline in days, snapshotted beside the flag
    /// at settlement. NULL for an ordinary grant (and for a first-auth grant settled before
    /// phase 7 — none of those was ever queued, the Docs/39 D5 refusal held).
    /// </summary>
    public short? ActivationDeadlineDays { get; set; }

    /// <summary>
    /// Docs/50 D8 (phase 7, 2026-12-26): when this grant was pushed to its data plane.
    /// NULL = not pushed yet. The push rule reads it: a live grant without it is pushed when
    /// it is the head, or when it is first-auth and every grant ahead of it is applied.
    /// </summary>
    public DateTime? AppliedAt { get; set; }

    /// <summary>
    /// Docs/50 phase 7 (2026-12-26): the account's cumulative usage when this grant started.
    /// The grant's own usage is the cumulative total minus this offset. NULL on a queued
    /// grant and on the legacy cohort (whose head keeps the stacked mapping).
    /// </summary>
    public long? UsageAtStart { get; set; }

    public DateTime Created { get; init; } = DateTime.Now;
}
