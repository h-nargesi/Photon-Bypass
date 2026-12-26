using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Static;
using PhotonBypass.ErrorHandler;
using Serilog;

namespace PhotonBypass.Infra.Services;

/// <summary>
/// The Roslyn host of the pricing scripts (Docs/29). One script per plan per
/// process (IDEAS 1): the first script of a plan is the one that runs until
/// the process restarts, and a broken one is compiled once and fails the same
/// way every time. A different script arriving later is reported once and
/// ignored, so an edit never changes prices halfway through a process.
/// </summary>
class PriceCalculator : IPriceCalculator
{
    /// <summary><c>Renewal.RateLimitInMeg</c> is TINYINT.</summary>
    private const int MaxBandwidthMeg = 255;

    private readonly ConcurrentDictionary<int, Entry> calculators = new();

    public IPlanCalculator GetCalculator(int plan_id, string code)
    {
        var entry = calculators.GetOrAdd(plan_id, _ => new Entry(code));

        if (!string.Equals(entry.Code, code, StringComparison.Ordinal))
        {
            entry.WarnScriptChanged(plan_id);
        }

        return entry.Calculator.Value;
    }

    public Task<PlanQuote> CalculatePackage(int plan_id, string code, PlanCalcInput input)
    {
        return Task.FromResult(Run(GetCalculator(plan_id, code), plan_id, input));
    }

    /// <summary>
    /// The calculator tester of the plan editor (Docs/33 D10): a one-off
    /// compile with no cache entry, so testing the textarea's draft neither
    /// replaces the plan's live calculator nor reports a script change.
    /// </summary>
    public Task<PlanQuote> TestScript(string code, PlanCalcInput input)
    {
        return Task.FromResult(Run(Compile(code), input.PlanId, input));
    }

    /// <summary>
    /// One calculator run: the output is checked against the contract and
    /// stamped with the plan id of the host, never of the script.
    /// </summary>
    private static PlanQuote Run(IPlanCalculator calculator, int plan_id, PlanCalcInput input)
    {
        var quote = calculator.Compute(input)
                    ?? throw new UserException("خروجی محاسبه‌گر پلن نامعتبر است!");

        EnsureValid(quote);

        return quote with { PlanId = plan_id };
    }

    /// <summary>
    /// The save-time validation of the admin plan form (Docs/29): a one-off
    /// compile with no cache entry, so validating an edited script neither
    /// replaces the plan's live calculator nor reports a script change.
    /// </summary>
    public void ValidateScript(string code)
    {
        Compile(code);
    }

    /// <summary>
    /// The contract of a calculator's output: a null axis is unlimited, a set
    /// one is a real limit within what the renewal columns can hold. A burst
    /// only exists on top of a base (Docs/37 D2). A fully unlimited grant is
    /// rejected (Docs/50 D4): it would never end, so nothing queued behind it
    /// could start.
    /// </summary>
    private static void EnsureValid(PlanQuote quote)
    {
        if (quote.Price < 0)
        {
            throw new UserException("قیمت محاسبه‌گر نمی‌تواند منفی باشد!");
        }

        if (quote.Days is null && quote.TrafficBytes is null)
        {
            throw new UserException("پلن باید زمان یا ترافیک محدود داشته باشد!",
                "The calculator returned neither Days nor TrafficBytes; a fully unlimited grant never ends and blocks the queue (Docs/50 D4).");
        }

        if (quote.Days is <= 0) Invalid("Days", quote.Days);
        if (quote.Connections is <= 0) Invalid("Connections", quote.Connections);
        if (quote.TrafficBytes is <= 0) Invalid("TrafficBytes", quote.TrafficBytes);
        if (quote.Bandwidth is < 1 or > MaxBandwidthMeg) Invalid("Bandwidth", quote.Bandwidth);

        // the burst is checked only when set: a null burst is the ordinary
        // no-burst plan and needs no base
        if (quote.BandwidthBurst is int burst
            && (quote.Bandwidth is not int baseline || burst < baseline || burst > MaxBandwidthMeg))
        {
            throw new UserException("خروجی محاسبه‌گر پلن نامعتبر است!",
                $"The calculator returned BandwidthBurst = {burst}; null means no burst, and a set burst needs its base and never exceeds it (Docs/37 D2).");
        }

        static void Invalid(string axis, object? value) =>
            throw new UserException("خروجی محاسبه‌گر پلن نامعتبر است!",
                $"The calculator returned {axis} = {value}; null means unlimited (Docs/29).");
    }

    private static IPlanCalculator Compile(string code)
    {
        var syntax_tree = CSharpSyntaxTree.ParseText(code);
        var assembly_name = Path.GetRandomFileName();
        var references = AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));

        // the default ALC keeps the script's IPlanCalculator identical to the host's
        var compilation = CSharpCompilation.Create(
            assembly_name,
            [syntax_tree],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));

        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);

        if (!result.Success)
        {
            throw new UserException("کد محاسبه‌گر پلن کامپایل نشد!",
                string.Join('\n', result.Diagnostics));
        }

        stream.Seek(0, SeekOrigin.Begin);
        var assembly = System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromStream(stream);
        var type = assembly.GetType("Calculator")
                   ?? throw new UserException("کد محاسبه‌گر پلن کلاس Calculator ندارد!");
        if (!typeof(IPlanCalculator).IsAssignableFrom(type))
        {
            throw new UserException("کد محاسبه‌گر پلن باید IPlanCalculator را پیاده کند!");
        }

        return (IPlanCalculator)Activator.CreateInstance(type)!;
    }

    /// <summary>
    /// One plan's live script. The compile runs once under concurrency and a
    /// failure is cached: the same plan fails the same way until it is
    /// restarted with a fixed script.
    /// </summary>
    private sealed class Entry(string code)
    {
        private int script_change_reported;

        public string Code { get; } = code;

        public Lazy<IPlanCalculator> Calculator { get; } =
            new(() => Compile(code), LazyThreadSafetyMode.ExecutionAndPublication);

        public void WarnScriptChanged(int plan_id)
        {
            if (Interlocked.Exchange(ref script_change_reported, 1) == 0)
            {
                Log.Warning("Pricing plan {PlanId}: the calculator script changed while running; the compiled calculator is kept until the process restarts (IDEAS 1).",
                    plan_id);
            }
        }
    }
}
