using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using PhotonBypass.Tools;

namespace PhotonBypass.Portal.Basical;

public static class PleskSecrets
{
    /// <summary>
    /// Layers the vhost's <c>private/secrets.json</c> over the other providers
    /// (Docs/19). The folder layout is <see cref="VhostPaths"/>'s — the same
    /// one the server configuration store resolves its folder from.
    /// </summary>
    public static WebApplicationBuilder AddPleskPrivateSecrets(this WebApplicationBuilder builder)
    {
        var secrets = VhostPaths.ResolveSecretsFile(builder.Environment.ContentRootPath);

        if (secrets != null)
        {
            builder.Configuration.AddJsonFile(secrets, optional: false, reloadOnChange: false);
        }

        return builder;
    }
}
