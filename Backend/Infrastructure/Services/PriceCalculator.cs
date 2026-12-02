using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Static;
using PhotonBypass.ErrorHandler;

namespace PhotonBypass.Infra.Services;

class PriceCalculator : IPriceCalculator
{
    private readonly ConcurrentDictionary<int, MethodInfo> methods = new();

    private static readonly string[] RequiredKeys = ["price", "days", "trafficBytes", "connections", "bandwidth"];

    public Task<PlanQuote> CalculatePackage(int plan_id, string code, PlanCalcInput input)
    {
        var method = methods.GetOrAdd(plan_id, _ => Compile(code));
        var json = JsonSerializer.Serialize(input, JsonOptions);
        var raw = method.Invoke(null, [json]) as string
                  ?? throw new UserException("خروجی محاسبه‌گر پلن نامعتبر است!");

        return Task.FromResult(Parse(plan_id, raw));
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static PlanQuote Parse(int plan_id, string raw)
    {
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;

        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new UserException("خروجی محاسبه‌گر پلن نامعتبر است!");
        }

        foreach (var key in RequiredKeys)
        {
            if (!root.TryGetProperty(key, out _))
            {
                throw new UserException("خروجی محاسبه‌گر پلن ناقص است!", $"Missing calculator key: {key}");
            }
        }

        var price = ReadInt(root, "price")
                    ?? throw new UserException("قیمت محاسبه‌گر نمی‌تواند خالی باشد!");

        if (price < 0)
        {
            throw new UserException("قیمت محاسبه‌گر نمی‌تواند منفی باشد!");
        }

        return new PlanQuote
        {
            PlanId = plan_id,
            Price = price,
            Days = (short?)ReadInt(root, "days"),
            TrafficBytes = ReadLong(root, "trafficBytes"),
            Connections = (byte?)ReadInt(root, "connections"),
            Bandwidth = ReadInt(root, "bandwidth"),
        };
    }

    private static int? ReadInt(JsonElement root, string name)
    {
        var value = root.GetProperty(name);
        return value.ValueKind == JsonValueKind.Null ? null : value.GetInt32();
    }

    private static long? ReadLong(JsonElement root, string name)
    {
        var value = root.GetProperty(name);
        return value.ValueKind == JsonValueKind.Null ? null : value.GetInt64();
    }

    private static MethodInfo Compile(string code)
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
        return type.GetMethod("Compute")
               ?? throw new UserException("کد محاسبه‌گر پلن متد Compute ندارد!");
    }
}
