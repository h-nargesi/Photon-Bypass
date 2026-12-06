namespace PhotonBypass.Domain.Plan;

/// <summary>
/// Contract of the C# stored in <c>PricingPlan.CalculatorCode</c>: one stateless
/// class named <c>Calculator</c> with a public parameterless constructor. One
/// instance is shared by every request of the plan.
/// </summary>
public interface IPlanCalculator
{
    /// <summary>Every axis is required; <see langword="null"/> means unlimited.</summary>
    PlanQuote Compute(PlanCalcInput input);
}

/// <summary>
/// The calculator output and the snapshot stored on the invoice. Every axis is
/// required; null on a limit means unlimited. <see cref="PlanId"/> is set by the
/// host, never by the script.
/// </summary>
public sealed record PlanQuote
{
    public int PlanId { get; init; }

    public required int Price { get; init; }

    public required byte? Connections { get; init; }

    public required short? Days { get; init; }

    public required long? TrafficBytes { get; init; }

    public required int? Bandwidth { get; init; }

    /// <summary>
    /// The burst rate above <see cref="Bandwidth"/> (Docs/37 D2): decided only
    /// by the calculator — no column on <c>PricingPlan</c>, no user input. Null
    /// means no burst, and a set burst needs its base.
    /// </summary>
    public required int? BandwidthBurst { get; init; }

    /// <summary>
    /// First-auth lifecycle (Docs/39 D3): host-stamped from the plan row like
    /// <see cref="PlanId"/> — never a script output, so the Roslyn contract of
    /// existing scripts is untouched.
    /// </summary>
    public bool StartsOnFirstAuth { get; init; }

    /// <summary>Activation deadline in days (Docs/39 D1); set when <see cref="StartsOnFirstAuth"/>.</summary>
    public short? ActivationDeadlineDays { get; init; }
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

    /// <summary>State twin of <see cref="StateBandwidth"/> for the burst axis (Docs/37 D8) — never a user input.</summary>
    public int? StateBandwidthBurst { get; init; }
}
