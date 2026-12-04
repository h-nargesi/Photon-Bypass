namespace PhotonBypass.Application.Management.Model;

/// <summary>API row of the admin plan catalog (Docs/33). Traffic is bytes on the wire.</summary>
public class PricingPlanRowModel
{
    public int Id { get; set; }

    public int GroupId { get; set; }

    public string GroupCode { get; set; } = null!;

    public string GroupTitle { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string Title { get; set; } = null!;

    public string Description { get; set; } = null!;

    public string CalculatorCode { get; set; } = null!;

    public bool Active { get; set; }

    /// <summary>The seeded website plan: its name and group are locked, and it cannot be deleted.</summary>
    public bool IsSystem { get; set; }

    public int? DaysBase { get; set; }

    public int? DaysCeiling { get; set; }

    public long? TrafficBase { get; set; }

    public long? TrafficCeiling { get; set; }

    public byte? ConnectionsBase { get; set; }

    public byte? ConnectionsCeiling { get; set; }

    public int? BandwidthBase { get; set; }

    public int? BandwidthCeiling { get; set; }

    /// <summary>Empty means the plan is offered in every realm (Docs/29).</summary>
    public List<int> RealmIds { get; set; } = [];

    public DateTime Created { get; set; }

    public string CreatedTitle { get; set; } = null!;
}

/// <summary>
/// Save payload of the admin plan form (Docs/33). <see cref="Name"/> and
/// <see cref="GroupId"/> are create-only, like the code of a user group; the
/// traffic axes are bytes.
/// </summary>
public class SavePricingPlanModel
{
    public int? Id { get; set; }

    public int? GroupId { get; set; }

    public string? Name { get; set; }

    public string? Title { get; set; }

    public string? Description { get; set; }

    public string? CalculatorCode { get; set; }

    public bool Active { get; set; }

    public int? DaysBase { get; set; }

    public int? DaysCeiling { get; set; }

    public long? TrafficBase { get; set; }

    public long? TrafficCeiling { get; set; }

    public byte? ConnectionsBase { get; set; }

    public byte? ConnectionsCeiling { get; set; }

    public int? BandwidthBase { get; set; }

    public int? BandwidthCeiling { get; set; }

    /// <summary>Null and empty are the same: every realm.</summary>
    public List<int>? RealmIds { get; set; }
}
