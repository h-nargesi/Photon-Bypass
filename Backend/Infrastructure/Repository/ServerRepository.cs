using Microsoft.Extensions.Caching.Memory;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.Infra.Database;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Tools;

namespace PhotonBypass.Infra.Repository;

/// <summary>
/// The server rows. Every entity-returning query runs through
/// <see cref="HydrateAsync"/>: a row's <see cref="ServerEntity.Config"/> lives
/// as files (Docs/20 D12) and is attached here, before the radius results go
/// into their 30 s cache — so a saved config reaches the sync paths within
/// that cache, never later. The legacy <c>Config</c> column is touched only by
/// the migration pair (Docs/20 D10).
/// </summary>
class ServerRepository(LocalDbContext context, IMemoryCache cache, IServerConfigStore configStore)
    : EditableRepository<ServerEntity>(context), IServerRepository
{
    private static readonly TimeSpan RadiusCacheDuration = TimeSpan.FromSeconds(30);

    private static readonly string ConfigColumn = EntityExtensions.GetColumnName<ServerEntity>(x => x.JsonConfig);

    private IServerConfigStore ConfigStore { get; } = configStore;

    public async Task<List<ServerEntity>> GetAllServers()
    {
        var result = await FindAsync(statement => statement
            .OrderBy($"{nameof(ServerEntity.Id)}"));

        return await HydrateAsync(result);
    }

    public async Task<ServerEntity?> GetServerById(int id)
    {
        var result = await FindAsync(statement => statement
            .Where($"{nameof(ServerEntity.Id)} = @id")
            .WithParameters(new { id }));

        return (await HydrateAsync(result)).FirstOrDefault();
    }

    public async Task<List<ServerEntity>> FindConflicts(string ip, string name, string domain, int exclude_id)
    {
        var result = await FindAsync(statement => statement
            .Where($"""
            {nameof(ServerEntity.Id)} <> @exclude_id
                and ({nameof(ServerEntity.IpAddress)} = @ip
                     or {nameof(ServerEntity.Name)} = @name
                     or {nameof(ServerEntity.DomainName)} = @domain)
            """)
            .WithParameters(new { ip, name, domain, exclude_id }));

        return await HydrateAsync(result);
    }

    public async Task<ServerEntity?> GetActiveNasInfo(string ip)
    {
        // the where-fragment must end at "@ip": a stray `")` inside the raw
        // string literal produced "Unclosed quotation mark" on a real database
        var result = await FindAsync(statement => statement
            .Where($"""
                    {nameof(ServerEntity.IsActive)} = 1
                        and ({nameof(ServerEntity.Features)} & @nas) > 0
                        and {nameof(ServerEntity.IpAddress)} = @ip
                    """)
            .WithParameters(new { ip, nas = ServerFeature.Nas }));

        return (await HydrateAsync(result)).FirstOrDefault();
    }

    public async Task<List<string>> GetAllActiveNasDomainInRealm(int? realm_id)
    {
        // the realm filter must stay inside the raw string: appending it to the
        // literal (which ends without a trailing newline/space) produced
        // "> 0and RealmId = ..." — a syntax error for every realm-scoped call
        var realm_filter = realm_id.HasValue
            ? $"and {nameof(ServerEntity.RealmId)} = @realm_id"
            : string.Empty;

        var sql = $"""
                   select {nameof(ServerEntity.DomainName)}
                   from {TableName}
                   where {nameof(ServerEntity.IsActive)} = 1 
                     and ({nameof(ServerEntity.Features)} & @nas) > 0
                     {realm_filter}
                   """;

        var result = await QueryAsync(sql, new { nas = ServerFeature.Nas, realm_id });

        return result.Select(n => (string)n.DomainName).ToList();
    }

    public async Task<List<ServerEntity>> GetActiveNasInRealmOrAll(int? realm_id)
    {
        var result = await FindAsync(statement => statement
            .Where($"""
                    {nameof(ServerEntity.IsActive)} = 1
                        and ({nameof(ServerEntity.Features)} & @nas) > 0
                        and (@realm_id is null or {nameof(ServerEntity.RealmId)} = @realm_id)
                    """)
            .WithParameters(new { nas = ServerFeature.Nas, realm_id }));

        return (await HydrateAsync(result))
            .GroupBy(server => server.RealmId)
            .ToDictionary(grouping => grouping.Key, grouping => grouping.First())
            .Values
            .ToList();
    }

    public async Task<List<ServerEntity>> GetAllActiveRadius()
    {
        return (await cache.GetOrCreateAsync(nameof(GetAllActiveRadius), async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = RadiusCacheDuration;

            return await LoadAllActiveRadius();
        }))!;
    }

    public async Task<List<ServerEntity>> GetActiveRadiusInRealmOrAll(int? realm_id)
    {
        return (await cache.GetOrCreateAsync($"{nameof(GetActiveRadiusInRealmOrAll)}:{realm_id}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = RadiusCacheDuration;

            return await LoadActiveRadiusInRealmOrAll(realm_id);
        }))!;
    }

    private async Task<List<ServerEntity>> LoadAllActiveRadius()
    {
        var result = await FindAsync(statement => statement
            .Where($"{nameof(ServerEntity.IsActive)} = 1 and ({nameof(ServerEntity.Features)} & @radius) > 0")
            .WithParameters(new { radius = ServerFeature.Radius }));

        return await HydrateAsync(result);
    }

    private async Task<List<ServerEntity>> LoadActiveRadiusInRealmOrAll(int? realm_id)
    {
        var result = await FindAsync(statement => statement
            .Where($"""
                    {nameof(ServerEntity.IsActive)} = 1
                        and ({nameof(ServerEntity.Features)} & @radius) > 0
                        and (@realm_id is null or {nameof(ServerEntity.RealmId)} = @realm_id)
                    """)
            .WithParameters(new { radius = ServerFeature.Radius, realm_id }));

        return (await HydrateAsync(result))
            .GroupBy(server => server.RealmId)
            .ToDictionary(grouping => grouping.Key, grouping => grouping.First())
            .Values
            .ToList();
    }

    public async Task<Dictionary<int, List<ServerEntity>>> GetAllActiveNasInRealm(IEnumerable<int> realm_ids)
    {
        // note: Dapper only expands list parameters in a bare "in @ids" clause,
        // a parenthesized "in (@ids)" fails to bind multiple values
        var result = await FindAsync(statement => statement
            .Where($"""
            {nameof(ServerEntity.IsActive)} = 1
                and ({nameof(ServerEntity.Features)} & @nas) > 0
                and {nameof(ServerEntity.RealmId)} in @realm_ids
            """)
            .WithParameters(new { realm_ids, nas = ServerFeature.Nas }));

        return (await HydrateAsync(result))
            .GroupBy(k => k.RealmId)
            .ToDictionary(k => k.Key, v => v.ToList());
    }

    public async Task<Dictionary<string, (int, int)>> GetServerIdByIpAddress(IEnumerable<string> ips)
    {
        var sql = $"""
                   select {nameof(ServerEntity.Id)}, {nameof(ServerEntity.RealmId)}, {nameof(ServerEntity.IpAddress)}
                   from {TableName}
                   where {nameof(ServerEntity.IpAddress)} in @ips
                   """;

        // the ips must be wrapped in an anonymous object: a bare list is not a
        // valid Dapper parameter template and never binds the @ips parameter
        var list = await QueryAsync(sql, new { ips });

        return list.ToDictionary(pair => (string)pair.IpAddress, pair => ((int)pair.Id, (int)pair.RealmId));
    }

    public async Task<Dictionary<int, ServerEntity>> GetActiveRadiusInRealm(IEnumerable<int> realm_ids)
    {
        var result = await FindAsync(statement => statement
            .Where($"""
            {nameof(ServerEntity.IsActive)} = 1
                and ({nameof(ServerEntity.Features)} & @radius) > 0
                and {nameof(ServerEntity.RealmId)} in @realm_ids
            """)
            .WithParameters(new { realm_ids, radius = ServerFeature.Radius }));

        return (await HydrateAsync(result))
            .GroupBy(k => k.RealmId)
            .ToDictionary(k => k.Key, v => v.First());
    }

    /// <summary>The legacy column values, raw — decryption is the migration's (Docs/20 D10).</summary>
    public async Task<List<LegacyServerConfig>> GetLegacyConfigs()
    {
        var sql = $"""
                   select {nameof(ServerEntity.Id)}, {ConfigColumn}
                   from {TableName}
                   where {ConfigColumn} is not null
                   """;

        return [.. await QueryAsync<LegacyServerConfig>(sql)];
    }

    public Task ClearLegacyConfig(int id)
    {
        var sql = $"update {TableName} set {ConfigColumn} = null where {nameof(ServerEntity.Id)} = @id";

        return ExecuteAsync(sql, new { id });
    }

    /// <summary>Attaches every row's file-backed config (Docs/20 D12) — the one place a <see cref="ServerEntity"/> gets its <see cref="ServerEntity.Config"/>.</summary>
    private async Task<List<ServerEntity>> HydrateAsync(IEnumerable<ServerEntity> rows)
    {
        var list = rows.ToList();

        foreach (var row in list)
        {
            row.Config = await ConfigStore.ReadAsync(row.Id);
        }

        return list;
    }
}
