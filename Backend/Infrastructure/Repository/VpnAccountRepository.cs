using Dapper;
using Microsoft.Data.SqlClient;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Business;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Infra.Database;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Tools;

namespace PhotonBypass.Infra.Repository;

class VpnAccountRepository(LocalDbContext context) : EditableRepository<VpnAccountEntity>(context), IVpnAccountRepository
{
    public override async Task Save(VpnAccountEntity entity)
    {
        try
        {
            await base.Save(entity);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            // the unique index closes the suggest/submit TOCTOU window of D3
            throw new UserException(
                "این نام کاربری VPN قبلا استفاده شده است!",
                $"Duplicate VPN username rejected by unique index: {ex.Message} (username={entity.Username})", 409);
        }
    }

    public async Task<List<VpnAccountEntity>> GetByUser(int user_id)
    {
        var result = await FindAsync(statement => statement
            .Where($"{nameof(VpnAccountEntity.UserId)} = @user_id")
            .WithParameters(new { user_id }));

        return [.. result];
    }

    public async Task<List<VpnAccountEntity>> GetByUsers(IEnumerable<int> user_ids)
    {
        var id_list = user_ids.ToList();

        if (id_list.Count == 0) return [];

        var result = await FindAsync(statement => statement
            .Where($"{nameof(VpnAccountEntity.UserId)} in @user_ids")
            .WithParameters(new { user_ids = id_list }));

        return [.. result];
    }

    public async Task<List<VpnAccountEntity>> GetVisibleByUser(int user_id)
    {
        var result = await FindAsync(statement => statement
            .Where($"{nameof(VpnAccountEntity.UserId)} = @user_id and {nameof(VpnAccountEntity.Status)} <> {(byte)VpnAccountStatus.Deactivated}")
            .WithParameters(new { user_id }));

        return [.. result];
    }

    public async Task<bool> HasManagedAccount(int realm_id)
    {
        var sql = $"""
                   select top 1 1
                   from {TableName}
                   where {nameof(VpnAccountEntity.RealmId)} = @realm_id
                     and {nameof(VpnAccountEntity.Status)} <> {(byte)VpnAccountStatus.Deactivated}
                   """;

        var result = await QueryAsync<int>(sql, new { realm_id });

        return result.Any();
    }

    public async Task<List<VpnAccountEntity>> GetVisibleByUsers(IEnumerable<int> user_ids)
    {
        var id_list = user_ids.ToList();

        if (id_list.Count == 0) return [];

        var result = await FindAsync(statement => statement
            .Where($"{nameof(VpnAccountEntity.UserId)} in @user_ids and {nameof(VpnAccountEntity.Status)} <> {(byte)VpnAccountStatus.Deactivated}")
            .WithParameters(new { user_ids = id_list }));

        return [.. result];
    }

    public async Task<VpnAccountEntity?> GetAccount(int id)
    {
        var result = await FindAsync(statement => statement
            .Where($"{nameof(VpnAccountEntity.Id)} = @id")
            .WithParameters(new { id }));

        return result.FirstOrDefault();
    }

    public async Task<VpnAccountEntity?> GetVisibleAccount(int id)
    {
        var result = await FindAsync(statement => statement
            .Where($"{nameof(VpnAccountEntity.Id)} = @id and {nameof(VpnAccountEntity.Status)} <> {(byte)VpnAccountStatus.Deactivated}")
            .WithParameters(new { id }));

        return result.FirstOrDefault();
    }

    public async Task<VpnAccountEntity?> GetAccount(string username)
    {
        var result = await FindAsync(statement => statement
            .Where($"{nameof(VpnAccountEntity.Username)} = @username")
            .WithParameters(new { username }));

        return result.FirstOrDefault();
    }

    public async Task<Dictionary<string, int>> GetAccountIdByUsername(IEnumerable<string> usernames)
    {
        var sql = $"""
                   select {nameof(VpnAccountEntity.Id)}, {nameof(VpnAccountEntity.Username)}
                   from {TableName}
                   where {nameof(VpnAccountEntity.Username)} in @usernames
                   """;

        var list = await QueryAsync(sql, new { usernames });

        return list.ToDictionary(pair => (string)pair.Username, pair => (int)pair.Id);
    }

    public async Task<Dictionary<int, string>> GetUsernamesByAccountId(IEnumerable<int> ids)
    {
        var sql = $"""
                   select {nameof(VpnAccountEntity.Id)}, {nameof(VpnAccountEntity.Username)}
                   from {TableName}
                   where {nameof(VpnAccountEntity.Id)} in @ids
                   """;

        var list = await QueryAsync(sql, new { ids });

        return list.ToDictionary(pair => (int)pair.Id, pair => (string)pair.Username);
    }

    public async Task<Dictionary<int, VpnAccountEntity>> GetActiveAccounts(IEnumerable<int> account_ids)
    {
        var result = await FindAsync(statement => statement
            .Where($"{nameof(VpnAccountEntity.Id)} in @account_ids and {nameof(VpnAccountEntity.Status)} = {(byte)VpnAccountStatus.Active}")
            .WithParameters(new { account_ids }));

        return result.ToDictionary(k => k.Id);
    }

    public async Task<List<VpnAccountEntity>> GetAll()
    {
        return [.. await FindAsync()];
    }

    public async Task<List<UserAccountOverviewModel>> GetAccountsOverview(IEnumerable<string> panel_usernames)
    {
        var usernames = panel_usernames.ToList();

        if (usernames.Count == 0) return [];

        var sql = $"""
                   select pu.{nameof(PanelUserEntity.Username)} as {nameof(UserAccountOverviewModel.Owner)}
                          , va.{nameof(VpnAccountEntity.UserId)}
                          , va.{nameof(VpnAccountEntity.Id)} as {nameof(UserAccountOverviewModel.AccountId)}
                          , va.{nameof(VpnAccountEntity.Username)}
                   , va.{nameof(VpnAccountEntity.RealmId)}
                           , realm.{nameof(RealmEntity.Name)} as {nameof(UserAccountOverviewModel.RealmName)}
                           , realm.{nameof(RealmEntity.Title)} as {nameof(UserAccountOverviewModel.RealmTitle)}
                           , va.{nameof(VpnAccountEntity.Status)}
                           , va.{nameof(VpnAccountEntity.Created)}
                            -- PlanState.RenewalId is the only "has a plan" signal: every plan column is
                            -- nullable (NULL = unlimited), so none of them can mark an account without a renewal
                            , case when state.RenewalId is null then 0 else 1 end as {nameof(UserAccountOverviewModel.HasPlan)}
                            -- Docs/50 phase 5: the timeline decides the badge — a usable current grant.
                            -- The materialized row wins; while a row is missing (never materialized) the
                            -- legacy view test is the fallback.
                            , case
                                when ent.CurrentGrantId is not null then 1
                                when ent.Id is not null then 0
                                when (state.ExpirationDate is null or state.ExpirationDate > @now)
                                 and (state.TrafficLeft is null or state.TrafficLeft >= 1048576) then 1
                                else 0
                              end as {nameof(UserAccountOverviewModel.HasUsablePlan)}
                            , isnull(ent.QueuedCount, 0) as {nameof(UserAccountOverviewModel.QueuedCount)}
                           , state.{nameof(UserAccountOverviewModel.SimultaneousUser)}
                           , state.{nameof(UserAccountOverviewModel.ExpirationDate)}
                           , state.{nameof(UserAccountOverviewModel.TrafficLimit)}
                           , state.{nameof(UserAccountOverviewModel.TrafficLeft)}
                           , state.{nameof(UserAccountOverviewModel.TrafficUsed)}
                            , state.{nameof(UserAccountOverviewModel.TimeLimitInDays)}
                             , state.{nameof(UserAccountOverviewModel.RateLimitInMeg)}
                            , state.{nameof(UserAccountOverviewModel.RateLimitBurstInMeg)}
                            , state.{nameof(UserAccountOverviewModel.FirstAuth)}
                            , state.{nameof(UserAccountOverviewModel.ActivationDate)}
                            , state.{nameof(UserAccountOverviewModel.LastConnectTime)}
                   from {TableName} va
                   join {PanelUserRepository.TableName} pu on va.{nameof(VpnAccountEntity.UserId)} = pu.{nameof(PanelUserEntity.Id)}
                   left join {RealmRepository.TableName} realm on va.{nameof(VpnAccountEntity.RealmId)} = realm.{nameof(RealmEntity.Id)}
                   -- PlanState = one row per account (latest renewal); never OUTER APPLY the per-renewal TotalPlanState view (Docs/14 M51).
                   left join PlanState state on state.Id = va.{nameof(VpnAccountEntity.Id)}
                   -- Docs/50 phase 5: the materialized timeline read model (one row per account)
                   left join {EntityExtensions.GetTableName<AccountEntitlementEntity>()} ent on ent.Id = va.{nameof(VpnAccountEntity.Id)}
                   where pu.{nameof(PanelUserEntity.Username)} in @usernames
                   order by va.{nameof(VpnAccountEntity.Id)}
                   """;

        var rows = await QueryAsync<UserAccountOverviewModel>(sql, new { usernames, now = DateTime.Now });

        return [.. rows];
    }

    public async Task<string> SuggestUsername(string base_username)
    {
        foreach (var candidate in AccountBusiness.SuggestVpnUsernameSequence(base_username))
        {
            if (await GetAccount(candidate) == null)
            {
                return candidate;
            }
        }

        throw new UserException("ظرفیت نام کاربری برای این کاربر تکمیل است!",
            $"No free VPN username suggestion within the length cap (Docs/22 D3): base={base_username}");
    }

    public Task UpdateWarningTimes(IEnumerable<int> account_ids)
    {
        var sql = $"""
                   update {TableName}
                   set {nameof(VpnAccountEntity.LastWarningTime)} = @now
                   where {nameof(VpnAccountEntity.Id)} in @account_ids
                   """;

        return ExecuteAsync(sql, new { account_ids, now = DateTime.Now });
    }

    public Task SetStatus(IEnumerable<int> account_ids, VpnAccountStatus status)
    {
        var sql = $"""
                   update {TableName}
                   set {nameof(VpnAccountEntity.Status)} = @status
                   where {nameof(VpnAccountEntity.Id)} in @account_ids
                   """;

        return ExecuteAsync(sql, new { account_ids, status = (byte)status });
    }

    public Task<int> SetStatusFrom(IEnumerable<int> account_ids, VpnAccountStatus from, VpnAccountStatus to)
    {
        var sql = $"""
                   update {TableName}
                   set {nameof(VpnAccountEntity.Status)} = @to
                   where {nameof(VpnAccountEntity.Id)} in @account_ids
                     and {nameof(VpnAccountEntity.Status)} = @from
                   """;

        return ExecuteAsync(sql, new { account_ids, from = (byte)from, to = (byte)to });
    }
}
