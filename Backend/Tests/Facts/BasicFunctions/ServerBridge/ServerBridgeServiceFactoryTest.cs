using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PhotonBypass.ServerBridge;

namespace PhotonBypass.Test.Facts.BasicFunctions.ServerBridge;

/// <summary>
/// Startup validation of <c>ServerBridgeOptions</c>: the data annotations
/// are enforced when the host starts (Docs/25 §4.1), and a valid slice
/// alone starts.
/// </summary>
public class ServerBridgeServiceFactoryTest : IDisposable
{
    private readonly string temp_root = Path.Combine(Path.GetTempPath(), "server-bridge-factory-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("30")]
    [InlineData("86401")]
    public void AddServerBridgeServices_InvalidIdleSeconds_FailsStartupValidation(string value)
    {
        using var host = BuildHost(new Dictionary<string, string?> { ["ServerBridgeOptions:SshTunnelIdleSeconds"] = value });

        var act = () => host.Start();

        act.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void AddServerBridgeServices_ValidOptions_Starts()
    {
        using var host = BuildHost(new Dictionary<string, string?> { ["ServerBridgeOptions:SshTunnelIdleSeconds"] = "900" });

        var act = () => host.Start();

        act.Should().NotThrow();
    }

    /// <summary>
    /// Empty content root (no appsettings bleed-in from the test output
    /// directory) and a Production host: Development would validate every
    /// service descriptor at Build, but this slice alone cannot resolve them.
    /// ValidateOnStart fires on Start — that is the behavior under test.
    /// </summary>
    private IHost BuildHost(Dictionary<string, string?> values)
    {
        Directory.CreateDirectory(temp_root);

        var builder = new HostApplicationBuilder(new HostApplicationBuilderSettings
        {
            EnvironmentName = Environments.Production,
            ContentRootPath = temp_root,
        });
        builder.Configuration.AddInMemoryCollection(values);

        builder.AddServerBridgeServices();

        return builder.Build();
    }

    public void Dispose()
    {
        if (Directory.Exists(temp_root))
        {
            Directory.Delete(temp_root, recursive: true);
        }
    }
}
