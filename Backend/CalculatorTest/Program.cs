using PhotonBypass.Domain.Plan;
using System.ComponentModel;
using System.Xml.Linq;
using static System.Runtime.InteropServices.JavaScript.JSType;

const long Traffic_GB = 1024L * 1024 * 1024;

static IPlanCalculator CalcuFactory(string name)
{
    IPlanCalculator result = name switch
    {
        "sys-group-traffic" => new SysGroupTraffic(),
        "sys-group-monthly" => new SysGroupMonthly(),
        "sys-group-bandwidth" => new SysGroupBandwidth(),
        "website-traffic" => new WebsiteBandwidth(),
        "website-monthly" => new WebsiteMonthly(),
        "website-bandwidth" => new WebsiteTraffic(),
        _ => throw new InvalidEnumArgumentException(nameof(name)),
    };
    return result;
}

static IPlanCalculator ReadCalculator(string title)
{
    Console.Write($"{title}: ");
    var data = Console.ReadLine() ?? string.Empty;

    try
    {
        return CalcuFactory(data);
    }
    catch
    {
        return ReadCalculator(title);
    }
}

static int? ReadInt(string title)
{
    Console.Write($"{title}: ");
    var data = Console.ReadLine();

    try
    {
        return string.IsNullOrEmpty(data) ? null : int.Parse(data);
    }
    catch
    {
        return ReadInt(title);
    }
}

static long? ReadLong(string title)
{
    Console.Write($"{title}: ");
    var data = Console.ReadLine();

    try
    {
        return string.IsNullOrEmpty(data) ? null : long.Parse(data) * Traffic_GB;
    }
    catch
    {
        return ReadInt(title);
    }
}

static PlanCalcInput ReadInput()
{
    return new PlanCalcInput
    {
        Users = ReadInt(nameof(PlanCalcInput.Users)),
        Days = ReadInt(nameof(PlanCalcInput.Days)),
        TrafficBytes = ReadLong(nameof(PlanCalcInput.TrafficBytes)),
        Bandwidth = ReadInt(nameof(PlanCalcInput.Bandwidth)),
    };
}

static void RunCommand()
{
    Console.WriteLine("================");
    Console.WriteLine();
    var calculator = ReadCalculator("Calculator");
    var input = ReadInput();
    var result = calculator.Compute(input);
    Console.WriteLine("----------------");
    Console.WriteLine($"{nameof(PlanQuote.Price)}: {result.Price}");
    Console.WriteLine($"{nameof(PlanQuote.Connections)}: {result.Connections}");
    Console.WriteLine($"{nameof(PlanQuote.Days)}: {result.Days}");
    Console.WriteLine($"{nameof(PlanQuote.TrafficBytes)}: {(result.TrafficBytes.HasValue ? result.TrafficBytes.Value / Traffic_GB : null)}");
    Console.WriteLine($"{nameof(PlanQuote.Bandwidth)}: {result.Bandwidth}");
    Console.WriteLine($"{nameof(PlanQuote.BandwidthBurst)}: {result.BandwidthBurst}");
    Console.WriteLine($"{nameof(PlanQuote.StartsOnFirstAuth)}: {result.StartsOnFirstAuth}");
    Console.WriteLine($"{nameof(PlanQuote.ActivationDeadlineDays)}: {result.ActivationDeadlineDays}");
}

Console.WriteLine("Hello!");
while (true)
{
    RunCommand();
}