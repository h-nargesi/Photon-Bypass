using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Domain.Servers.Entity;

namespace PhotonBypass.Infra.Services;

public static class ServerConfigProtectionWiring
{
    private const string Purpose = "ServerEntity.Config.v1";

    /// <summary>
    /// Legacy reads only (Docs/20 D11): the server configurations live as
    /// files (D7) and nothing writes <see cref="ServerEntity.JsonConfig"/>
    /// anymore — the startup migration (D10) is the one reader left and
    /// decrypts the rows of the previous releases with this ASP.NET Data
    /// Protection wiring. Keys are file-based under {app base dir}/data-protection-keys:
    /// the folder must survive the first publish of this release, or the legacy
    /// rows cannot be migrated (recovery = re-entering the configs). It becomes
    /// dead once every row is migrated; the wiring goes with the next release.
    /// </summary>
    public static void WireServerConfigProtection(this IServiceCollection services)
    {
        var keys_directory = new DirectoryInfo(
            Path.Combine(AppContext.BaseDirectory, "data-protection-keys"));

        var provider = new ServiceCollection()
            .AddDataProtection()
            .PersistKeysToFileSystem(keys_directory)
            .SetApplicationName("Photon-Bypass")
            .Services
            .BuildServiceProvider();

        var protector = provider.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector(Purpose);

        ServerConfigProtection.ProtectImpl = protector.Protect;
        ServerConfigProtection.UnprotectImpl = protector.Unprotect;
    }
}
