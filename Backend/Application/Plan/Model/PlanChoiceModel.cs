namespace PhotonBypass.Application.Plan.Model;

/// <summary>
/// One pricing plan as the purchase flow lists it (Docs/34 D1): identity,
/// caption and the axis bounds the form builds its menus from. An axis is
/// constrained only when its base and ceiling are both set — a null pair is
/// open and the calculator decides it, so the form disables that menu.
/// Traffic bounds are bytes on the wire (Docs/24 D8); the form converts.
/// </summary>
public class PlanChoiceModel
{
    public int Id { get; init; }

    public string Title { get; init; } = null!;

    public string Description { get; init; } = null!;

    public int? DaysBase { get; init; }

    public int? DaysCeiling { get; init; }

    public long? TrafficBaseBytes { get; init; }

    public long? TrafficCeilingBytes { get; init; }

    public int? ConnectionsBase { get; init; }

    public int? ConnectionsCeiling { get; init; }

    public int? BandwidthBase { get; init; }

    public int? BandwidthCeiling { get; init; }

    /// <summary>First-auth lifecycle (Docs/39): the card renders the «شروع با اولین اتصال» label.</summary>
    public bool StartsOnFirstAuth { get; init; }
}
