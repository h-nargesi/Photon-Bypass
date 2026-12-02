using System.Collections.Concurrent;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Static;
using PhotonBypass.ErrorHandler;

namespace PhotonBypass.Infra.Services;

class PriceCalculator : IPriceCalculator
{
    private readonly ConcurrentDictionary<int, IPlanCalculator> calculators = new();

    public Task<PlanQuote> CalculatePackage(int plan_id, string code, PlanCalcInput input)
    {
        var calculator = calculators.GetOrAdd(plan_id, _ => Compile(code));
        var quote = calculator.Compute(input)
                    ?? throw new UserException("خروجی محاسبه‌گر پلن نامعتبر است!");

        if (quote.Price < 0)
        {
            throw new UserException("قیمت محاسبه‌گر نمی‌تواند منفی باشد!");
        }

        return Task.FromResult(quote with { PlanId = plan_id });
    }

    private static IPlanCalculator Compile(string code)
    {
        var syntax_tree = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(code);
        var assembly_name = Path.GetRandomFileName();
        var references = AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
            .Select(assembly => Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(assembly.Location));

        var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(
            assembly_name,
            [syntax_tree],
            references,
            new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(
                Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));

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
}
