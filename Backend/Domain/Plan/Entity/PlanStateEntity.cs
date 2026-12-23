using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

using PhotonBypass.Domain.Account.Model;

namespace PhotonBypass.Domain.Plan.Entity;

[Table("PlanState")]
public class PlanStateEntity : IRenewalEntity, IBaseEntity
{
    [Key]
    public int Id { get; set; }

    public string Username { get; set; } = null!;

    /// <summary>The latest renewal's id; NULL = the account has no renewal (Docs/29).</summary>
    public int? RenewalId { get; set; }

    /// <summary>Owner panel user (Docs/22): the view joins VpnAccount.UserId in.</summary>
    public int UserId { get; set; }

    public VpnAccountStatus Status { get; set; }

    // Plan Info (Latest Renewal)
    public byte? SimultaneousUser { get; set; }

    /// <summary>Realm of the VPN account (Docs/22 §2: NOT NULL — bucket-0 is gone).</summary>
    public int RealmId { get; set; }

    public long? TrafficLimit { get; set; }

    public short? TimeLimitInDays { get; set; }

    public int? RateLimitInMeg { get; set; }

    /// <summary>Burst twin of <see cref="RateLimitInMeg"/> from the renewal (Docs/37); NULL = no burst.</summary>
    public int? RateLimitBurstInMeg { get; set; }

    /// <summary>First-auth lifecycle of the latest renewal (Docs/39).</summary>
    public bool FirstAuth { get; set; }

    /// <summary>NULL = the first-auth activation is still pending (Docs/39 D8).</summary>
    public DateTime? ActivationDate { get; set; }

    // Last Usage Info
    public DateTime? LastConnectTime { get; set; }

    [NotMapped]
    public bool LastConnectionWasSuccessful { get; set; }

    [NotMapped]
    public string? LastConnectionMessage { get; set; }

    public long TrafficUsed { get; set; }

    // Remains
    public DateTime? ExpirationDate { get; set; }

    public long? TrafficLeft { get; set; }

    [NotMapped]
    public TimeSpan? TimeLeft => ExpirationDate - DateTime.Now;

    // Docs/50 §5.1: the numerators are stacked (merged policy) while the
    // denominators are the latest renewal's own limits — both percents are
    // clamped to 0..100 so no progress bar overflows and IsFinishing keeps
    // reading a sane value until the sequential model replaces the formula
    [NotMapped]
    public double? TrafficLeftPercent => TrafficLeft.HasValue && TrafficLimit.HasValue
        ? Math.Clamp(100 * TrafficLeft.Value / (double)TrafficLimit.Value, 0, 100)
        : null;

    [NotMapped]
    public double? TimeLeftPercent => TimeLeft.HasValue && TimeLimitInDays.HasValue
        ? Math.Clamp(100 * TimeLeft.Value.TotalDays / TimeLimitInDays.Value, 0, 100)
        : null;

    public DateTime Created { get; init; } = DateTime.Now;
}
