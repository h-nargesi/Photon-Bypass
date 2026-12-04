using System.Reflection;
using FluentAssertions;
using PhotonBypass.Test.Facts.BasicFunctions.Infrastructure;
using PhotonBypass.Test.Facts.LocalDatabase;
using PhotonBypass.Test.Facts.Mikrotik;
using PhotonBypass.Test.Facts.Scenario;
using PhotonBypass.Test.Facts.Xui;
using PhotonBypass.Test.Initializer;

namespace PhotonBypass.Test.Facts.Initializer;

/// <summary>
/// Locks the prerequisite tag of every test class to the infrastructure its
/// harness touches, so that <c>dotnet test --filter 'Prerequisite!=Vm'</c>
/// keeps every class that needs less and leaves out every class that boots a
/// VM or opens a database. A class that drifts from its harness fails here, on
/// every host, instead of only on the host that lacks the prerequisite.
/// </summary>
public class PrerequisiteTagTest
{
    private const string ConfigureWebHost = "ConfigureWebHost";

    private static readonly string[] VmCollections = [XuiPanelTestCollection.Name, MikrotikBaseTestCollection.Name];

    [Fact]
    public void EveryTestClass_DeclaresThePrerequisiteOfItsHarness()
    {
        var mismatches =
            from testClass in TestClasses()
            let expected = Expected(testClass)
            let declared = DeclaredPrerequisites(AttributesOf(testClass))
            where !declared.SetEquals(expected)
            select $"{testClass.FullName}: tagged [{string.Join(", ", declared)}], "
                   + $"harness needs [{string.Join(", ", expected)}]";

        string.Join(Environment.NewLine, mismatches)
            .Should().BeEmpty(because: "every test class carries the tag of its harness");
    }

    [Fact]
    public void Prerequisite_IsDeclaredOnClassesOnly()
    {
        var methods =
            from testClass in TestClasses()
            from method in testClass.GetMethods()
            where DeclaredPrerequisites(method.GetCustomAttributesData()).Any()
            select $"{testClass.FullName}.{method.Name}";

        string.Join(Environment.NewLine, methods)
            .Should().BeEmpty(because: "a prerequisite belongs to the harness of the class, not to one test");
    }

    [Fact]
    public void HarnessRule_ClassifiesTheAnchors()
    {
        var anchors = new (Type Class, string? Expected)[]
        {
            (typeof(RegisterAndBuy), TestPrerequisite.Vm),
            (typeof(CaptchaTest), TestPrerequisite.Vm),
            (typeof(XuiPanelSmokeTest), TestPrerequisite.Vm),
            (typeof(MikrotikTunnelTest), TestPrerequisite.Vm),
            (typeof(ServerRepositoryTest), TestPrerequisite.Mssql),
            (typeof(TestAppSettingsHostTest), null),
            (typeof(PriceCalculatorTest), null),
        };

        foreach (var (testClass, expected) in anchors)
        {
            PrerequisiteOf(testClass).Should().Be(expected, because: $"it is the harness of {testClass.Name}");
        }
    }

    /// <summary>
    /// The prerequisite read from the shape of the class: a member of a VM
    /// collection, or of a class fixture that boots the scenario VM, needs the
    /// VMs; any other class built on the OutSource level needs the database.
    /// </summary>
    internal static string? PrerequisiteOf(Type testClass)
    {
        if (VmCollections.Contains(CollectionName(testClass)) || BootsAScenarioVm(testClass))
        {
            return TestPrerequisite.Vm;
        }

        return typeof(OutSourceLevelServiceInitializer).IsAssignableFrom(testClass)
            ? TestPrerequisite.Mssql
            : null;
    }

    private static string[] Expected(Type testClass)
    {
        return PrerequisiteOf(testClass) is { } prerequisite ? [prerequisite] : [];
    }

    /// <summary>The attributes of the class and of every base, the way xUnit v2 collects class traits.</summary>
    private static IEnumerable<CustomAttributeData> AttributesOf(Type testClass)
    {
        for (var current = testClass; current != null; current = current.BaseType)
        {
            foreach (var attribute in current.GetCustomAttributesData())
            {
                yield return attribute;
            }
        }
    }

    /// <summary>xUnit v2 keeps the arguments of its trait attribute, so they are read from the metadata.</summary>
    private static HashSet<string> DeclaredPrerequisites(IEnumerable<CustomAttributeData> attributes)
    {
        return attributes
            .Where(attribute => attribute.AttributeType == typeof(TraitAttribute))
            .Select(attribute => attribute.ConstructorArguments)
            .Where(arguments => arguments.Count == 2 && Equals(arguments[0].Value, TestPrerequisite.Key))
            .Select(arguments => arguments[1].Value as string ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static string? CollectionName(Type testClass)
    {
        return testClass.GetCustomAttributesData()
            .FirstOrDefault(attribute => attribute.AttributeType == typeof(CollectionAttribute))?
            .ConstructorArguments
            .Select(argument => argument.Value)
            .OfType<string>()
            .SingleOrDefault();
    }

    private static IEnumerable<Type> TestClasses()
    {
        return typeof(PrerequisiteTagTest).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false })
            .Where(type => type.GetMethods().Any(method => method.GetCustomAttributes<FactAttribute>().Any()));
    }

    private static bool BootsAScenarioVm(Type testClass)
    {
        return testClass.GetInterfaces()
            .Where(entry => entry.IsGenericType && entry.GetGenericTypeDefinition() == typeof(IClassFixture<>))
            .Select(entry => entry.GetGenericArguments()[0])
            .Any(fixture => InheritsTheVmBootingHostConfiguration(fixture)
                             && typeof(ProgramLevelInitializer.Factory).IsAssignableFrom(fixture));
    }

    private static bool InheritsTheVmBootingHostConfiguration(Type fixture)
    {
        return fixture.GetMethod(ConfigureWebHost, BindingFlags.Instance | BindingFlags.NonPublic)?.DeclaringType
               == typeof(ProgramLevelInitializer.Factory);
    }
}
