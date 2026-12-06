using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PhotonBypass.Domain.Plan.Entity;

/// <summary>
/// What a customer buys (Docs/29). One group, many realms, one calculator script.
/// An empty limit pair means that axis is unset. On the renewal, unset means
/// the calculator decides, including unlimited.
/// </summary>
[Table("PricingPlan")]
public class PricingPlanEntity : IBaseEntity
{
    public const string WebsiteName = "website";

    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public int GroupId { get; set; }

    public string Name { get; set; } = null!;

    public string Title { get; set; } = null!;

    public string Description { get; set; } = null!;

    public string CalculatorCode { get; set; } = null!;

    public bool Active { get; set; } = true;

    /// <summary>
    /// First-auth lifecycle (Docs/39): the time window starts at the user's first
    /// successful authentication — User Manager only; the x-ui adapter refuses it.
    /// </summary>
    public bool StartsOnFirstAuth { get; set; }

    /// <summary>
    /// Panel-enforced use-it-or-lose-it bound (Docs/39 D2): written as the renewal's
    /// initial <c>ExpirationDate</c>. Required when <see cref="StartsOnFirstAuth"/>.
    /// </summary>
    public short? ActivationDeadlineDays { get; set; }

    public int? DaysBase { get; set; }

    public int? DaysCeiling { get; set; }

    public long? TrafficBase { get; set; }

    public long? TrafficCeiling { get; set; }

    public byte? ConnectionsBase { get; set; }

    public byte? ConnectionsCeiling { get; set; }

    public int? BandwidthBase { get; set; }

    public int? BandwidthCeiling { get; set; }

    public DateTime Created { get; init; } = DateTime.Now;

    /// <summary>Code of <see cref="GroupId"/>, attached by <c>GetForQuote</c>; never written.</summary>
    [NotMapped]
    public string GroupCode { get; set; } = "";
}
