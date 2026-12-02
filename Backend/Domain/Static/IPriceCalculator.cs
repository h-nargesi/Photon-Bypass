using PhotonBypass.Domain.Plan;

namespace PhotonBypass.Domain.Static;

public interface IPriceCalculator
{
    /// <summary>
    /// Compiles <paramref name="code"/> once per <paramref name="plan_id"/>.
    /// A later edit is unsellable until the process restarts.
    /// </summary>
    Task<PlanQuote> CalculatePackage(int plan_id, string code, PlanCalcInput input);
}
