using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Infra.Database;
using PhotonBypass.Infra.Repository.DbContext;

namespace PhotonBypass.Infra.Repository;

class PricingPlanRepository(LocalDbContext context) : EditableRepository<PricingPlanEntity>(context), IPricingPlanRepository
{
    public async Task<List<PricingPlanChoice>> GetForPurchase(int group_id, int? realm_id)
    {
        // One round trip, no script column. A plan bound to no realm is offered
        // in every realm; a null realm skips the realm filter. The axis bounds
        // ride along so the form can build its menus (Docs/34 D2).
        var sql = $"""
                   SELECT p.{nameof(PricingPlanChoice.Id)}
                        , p.{nameof(PricingPlanEntity.GroupId)}
                        , p.{nameof(PricingPlanEntity.Name)}
                        , p.{nameof(PricingPlanEntity.Title)}
                        , p.{nameof(PricingPlanEntity.Description)}
                        , p.{nameof(PricingPlanChoice.DaysBase)}
                        , p.{nameof(PricingPlanChoice.DaysCeiling)}
                        , p.{nameof(PricingPlanChoice.TrafficBase)}
                        , p.{nameof(PricingPlanChoice.TrafficCeiling)}
                        , p.{nameof(PricingPlanChoice.ConnectionsBase)}
                        , p.{nameof(PricingPlanChoice.ConnectionsCeiling)}
                         , p.{nameof(PricingPlanChoice.BandwidthBase)}
                         , p.{nameof(PricingPlanChoice.BandwidthCeiling)}
                         , p.{nameof(PricingPlanChoice.StartsOnFirstAuth)}
                    FROM {TableName} p
                   WHERE p.{nameof(PricingPlanEntity.GroupId)} = @group_id
                     AND p.{nameof(PricingPlanEntity.Active)} = 1
                     AND (@realm_id IS NULL
                          OR NOT EXISTS (SELECT 1 FROM PricingPlanRealm pr WHERE pr.PlanId = p.{nameof(PricingPlanEntity.Id)})
                          OR EXISTS (SELECT 1 FROM PricingPlanRealm pr
                                     WHERE pr.PlanId = p.{nameof(PricingPlanEntity.Id)} AND pr.RealmId = @realm_id))
                   ORDER BY p.{nameof(PricingPlanEntity.Name)}
                   """;

        var rows = await QueryAsync<PricingPlanChoice>(sql, new { group_id, realm_id });

        return [.. rows];
    }

    public async Task<PricingPlanEntity?> GetForQuote(int plan_id)
    {
        // One round trip: the plan with its script and the code of its group
        var sql = $"""
                   SELECT p.*
                        , g.{nameof(UserGroupEntity.Code)} AS {nameof(PricingPlanEntity.GroupCode)}
                   FROM {TableName} p
                   JOIN {UserGroupRepository.TableName} g ON g.{nameof(UserGroupEntity.Id)} = p.{nameof(PricingPlanEntity.GroupId)}
                   WHERE p.{nameof(PricingPlanEntity.Id)} = @plan_id
                     AND p.{nameof(PricingPlanEntity.Active)} = 1
                   """;

        var rows = await QueryAsync<PricingPlanEntity>(sql, new { plan_id });

        return rows.FirstOrDefault();
    }

    public async Task<bool> AnyOfGroup(int group_id)
    {
        var sql = $"""
                   SELECT CASE WHEN EXISTS (
                       SELECT 1 FROM {TableName} p
                       WHERE p.{nameof(PricingPlanEntity.GroupId)} = @group_id)
                   THEN 1 ELSE 0 END
                   """;

        return await ExecuteScalarAsync<int>(sql, new { group_id }) == 1;
    }

    public async Task<List<PricingPlanEntity>> GetAll()
    {
        var rows = await FindAsync(statement => statement
            .OrderBy($"{nameof(PricingPlanEntity.Name)}"));

        return [.. rows];
    }

    public async Task<PricingPlanEntity?> GetById(int plan_id)
    {
        var rows = await FindAsync(statement => statement
            .Where($"{nameof(PricingPlanEntity.Id)} = @plan_id")
            .WithParameters(new { plan_id }));

        return rows.FirstOrDefault();
    }

    public async Task<Dictionary<int, List<int>>> GetRealms(IReadOnlyCollection<int> plan_ids)
    {
        if (plan_ids.Count == 0)
        {
            return [];
        }

        // one round trip for the whole admin list — no per-plan realm query
        var sql = """
                  SELECT pr.PlanId, pr.RealmId
                  FROM PricingPlanRealm pr
                  WHERE pr.PlanId IN @plan_ids
                  """;

        var rows = await QueryAsync<PlanRealmRow>(sql, new { plan_ids });

        return rows
            .GroupBy(row => row.PlanId)
            .ToDictionary(group => group.Key, group => group.Select(row => row.RealmId).ToList());
    }

    public async Task ReplaceRealms(int plan_id, IReadOnlyCollection<int> realm_ids)
    {
        // whole-set replace inside the caller's open transaction; an empty
        // set means the plan is offered in every realm
        var delete = """
                     DELETE FROM PricingPlanRealm
                     WHERE PlanId = @plan_id
                     """;

        await ExecuteAsync(delete, new { plan_id });

        var ids = realm_ids.Distinct().ToArray();

        if (ids.Length == 0)
        {
            return;
        }

        var insert = """
                     INSERT INTO PricingPlanRealm (PlanId, RealmId)
                     VALUES (@plan_id, @realm_id)
                     """;

        await ExecuteAsync(insert, ids.Select(realm_id => new { plan_id, realm_id }));
    }

    public async Task<bool> AnyInvoice(int plan_id)
    {
        // Invoice.PlanId carries no FK, so this is the only delete guard
        var sql = """
                  SELECT CASE WHEN EXISTS (
                      SELECT 1 FROM Invoice
                      WHERE PlanId = @plan_id)
                  THEN 1 ELSE 0 END
                  """;

        return await ExecuteScalarAsync<int>(sql, new { plan_id }) == 1;
    }

    private sealed class PlanRealmRow
    {
        public int PlanId { get; set; }

        public int RealmId { get; set; }
    }
}
