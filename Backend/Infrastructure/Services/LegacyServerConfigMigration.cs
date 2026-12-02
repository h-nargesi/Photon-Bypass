using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.JsonType;
using Serilog;

namespace PhotonBypass.Infra.Services;

/// <summary>
/// One-time, idempotent startup sweep (Docs/20 D10): every server row that
/// still carries its config in the legacy <c>Server.Config</c> column gets
/// its <c>&lt;id&gt;.config</c> / <c>&lt;id&gt;.key</c> files, then the
/// column is cleared. A row that cannot be decrypted or parsed is left
/// untouched and logged; a failing database is logged and tolerated — the
/// host starts anyway and the sweep runs again at the next start. Logs carry
/// ids and transports only, never config content.
/// </summary>
public sealed class LegacyServerConfigMigration(IServiceScopeFactory scopeFactory, IServerConfigStore store) : IHostedService
{
    private readonly IServiceScopeFactory scope_factory = scopeFactory;

    private readonly IServerConfigStore store = store;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            // the repository is scoped (its connection is): a hosted service opens its own scope
            using var scope = scope_factory.CreateScope();
            var server_repo = scope.ServiceProvider.GetRequiredService<IServerRepository>();

            var rows = await server_repo.GetLegacyConfigs();

            foreach (var row in rows)
            {
                // the file is already there (a former run stopped before clearing, or an operator put it):
                // the key may still live only in the column — save it before the column goes
                if (store.Exists(row.Id))
                {
                    if (!store.HasSshKey(row.Id) && ReadLegacy(row.Config)?.SshConfig?.PrivateKey is { Length: > 0 } key)
                    {
                        await store.WriteKeyAsync(row.Id, key);
                    }

                    await server_repo.ClearLegacyConfig(row.Id);

                    Log.Information("Server config legacy column cleared, the file was already there: id={0}", row.Id);
                    continue;
                }

                var config = ReadLegacy(row.Config);

                if (config == null)
                {
                    Log.Warning("Server config of a legacy row cannot be read; its column is kept for a manual migration: id={0}", row.Id);
                    continue;
                }

                // the row's config first, then its key, then the column: every interruption leaves a readable state
                await store.WriteAsync(row.Id, config);

                if (config.SshConfig?.PrivateKey is { Length: > 0 } keyText)
                {
                    await store.WriteKeyAsync(row.Id, keyText);
                }

                await server_repo.ClearLegacyConfig(row.Id);

                Log.Information("Server config migrated to its file: id={0}, transport={1}", row.Id, config.Transport);
            }

            if (rows.Count > 0)
            {
                Log.Information("Server config legacy migration handled {0} row(s)", rows.Count);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error(ex, "The server config legacy migration did not complete; the host starts anyway and it runs again at the next start");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>The config of a legacy column value: plaintext passes through, a protected one needs the wired delegate.</summary>
    private static ServerConfiguration? ReadLegacy(string? stored)
    {
        var json = ServerConfigProtection.Unprotect(stored ?? string.Empty);

        if (json == null) return null;

        try
        {
            return JsonSerializer.Deserialize<ServerConfiguration>(json, ServerConfigJson.Read);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
