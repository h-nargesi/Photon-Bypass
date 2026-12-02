using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.JsonType;
using PhotonBypass.Domain.Servers.Types;

namespace PhotonBypass.Test.Mock.MockLocalRepository;

/// <summary>
/// In-memory stand-in of the server configuration store (Docs/20 D7) for
/// unit-level tests: the configs keyed by server id, copied in and out, the
/// private key kept apart exactly as the file store keeps it — never inside a
/// config. One instance per test host.
/// </summary>
internal sealed class ServerConfigStoreMoq : IServerConfigStore, IUnitLevelService
{
    private readonly ConcurrentDictionary<int, ServerConfiguration> configs = new();

    private readonly ConcurrentDictionary<int, string> keys = new();

    public Task<ServerConfiguration?> ReadAsync(int id)
    {
        if (!configs.TryGetValue(id, out var stored)) return Task.FromResult<ServerConfiguration?>(null);

        var config = ServerConfigMask.WithoutKey(stored);

        if (keys.TryGetValue(id, out var key))
        {
            config.SshConfig ??= new SshConfig();
            config.SshConfig.PrivateKey = key;
        }

        return Task.FromResult<ServerConfiguration?>(config);
    }

    public Task WriteAsync(int id, ServerConfiguration config)
    {
        configs[id] = ServerConfigMask.WithoutKey(config);

        return Task.CompletedTask;
    }

    public Task WriteKeyAsync(int id, string? privateKey)
    {
        if (string.IsNullOrWhiteSpace(privateKey))
        {
            keys.TryRemove(id, out _);
        }
        else
        {
            keys[id] = privateKey.Trim();
        }

        return Task.CompletedTask;
    }

    public Task<string?> ReadKeyAsync(int id) => Task.FromResult(keys.TryGetValue(id, out var key) ? key : null);

    public bool HasSshKey(int id) => keys.ContainsKey(id);

    public bool Exists(int id) => configs.ContainsKey(id);

    public static void CreateInstance(IServiceCollection services)
    {
        // registered after the application services: the last registration of
        // the interface wins, so no unit-level test ever builds the file store
        services.AddSingleton<ServerConfigStoreMoq>();
        services.AddSingleton<IServerConfigStore>(provider => provider.GetRequiredService<ServerConfigStoreMoq>());
    }
}
