namespace PhotonBypass.Domain.Plan.Model;

/// <summary>
/// A plan as the purchase flow lists it: identity, caption and the axis
/// bounds the form offers (Docs/34 D2). The calculator script is read for
/// the one plan that is quoted (<c>IPricingPlanRepository.GetForQuote</c>).
/// An axis is constrained only when its base and ceiling are both set; a
/// null pair is open — the calculator decides it.
/// </summary>
public class PricingPlanChoice
{
    public int Id { get; set; }

    public int GroupId { get; set; }

    public string Name { get; set; } = null!;

    public string Title { get; set; } = null!;

    public string Description { get; set; } = null!;

    public int? DaysBase { get; set; }

    public int? DaysCeiling { get; set; }

    /// <summary>Traffic bounds in bytes (Docs/24 D8): the form converts to GB.</summary>
    public long? TrafficBase { get; set; }

    public long? TrafficCeiling { get; set; }

    public byte? ConnectionsBase { get; set; }

    public byte? ConnectionsCeiling { get; set; }

    public int? BandwidthBase { get; set; }

    public int? BandwidthCeiling { get; set; }

    /// <summary>First-auth lifecycle (Docs/39): the card renders the «شروع با اولین اتصال» label.</summary>
    public bool StartsOnFirstAuth { get; set; }
}
