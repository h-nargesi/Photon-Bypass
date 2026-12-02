namespace PhotonBypass.Domain.Plan;

/// <summary>
/// The snapshot stored on the invoice. Null on a limit means unlimited.
/// </summary>
public sealed class PlanQuote
{
    public int PlanId { get; init; }

    public int Price { get; init; }

    public byte? Connections { get; init; }

    public short? Days { get; init; }

    public long? TrafficBytes { get; init; }

    public int? Bandwidth { get; init; }
}

/// <summary>
/// Narrow calculator input. No password or contact data.
/// </summary>
public sealed class PlanCalcInput
{
    public int PlanId { get; init; }

    public string GroupCode { get; init; } = "";

    public int? Users { get; init; }

    public int? Days { get; init; }

    public long? TrafficBytes { get; init; }

    public int? Bandwidth { get; init; }

    public int? StateUsers { get; init; }

    public int? StateDays { get; init; }

    public long? StateTrafficBytes { get; init; }

    public int? StateBandwidth { get; init; }
}
