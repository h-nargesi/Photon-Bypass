using PhotonBypass.Domain.Plan;

namespace PhotonBypass.Domain.Static;

public interface IPriceCalculator
{
    /// <summary>
    /// The compiled calculator of a plan: one script per plan per process
    /// (IDEAS 1). The first script wins until the process restarts; a later,
    /// different one is reported once and ignored. A broken script is compiled
    /// once and then fails every time the same way.
    /// </summary>
    IPlanCalculator GetCalculator(int plan_id, string code);

    /// <summary>Runs the plan's calculator and checks its output against the contract.</summary>
    Task<PlanQuote> CalculatePackage(int plan_id, string code, PlanCalcInput input);

    /// <summary>
    /// Save-time validation of a plan's script (Docs/29): compiles it once,
    /// uncached, and never touches the per-plan calculator cache — the plan
    /// keeps its first compiled script until the process restarts.
    /// </summary>
    void ValidateScript(string code);

    /// <summary>
    /// The calculator tester of the plan editor (Docs/33 D10): compiles the
    /// draft script of the textarea once, uncached — like
    /// <see cref="ValidateScript"/>, it never touches the per-plan calculator
    /// cache — runs it with the given input and checks the output against
    /// the contract, so the admin sees exactly what a purchase would accept.
    /// </summary>
    Task<PlanQuote> TestScript(string code, PlanCalcInput input);
}
