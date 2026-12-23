using Dapper;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Application.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using PhotonBypass.Test.Tools;

namespace PhotonBypass.Test.Facts.LocalDatabase;

/// <summary>
/// Real-database coverage of the Docs/50 D11 cohort backfill (phase 9) — the guarded block
/// of the shipped <c>Renewal.sql</c>, run exactly as deploy.sh runs it. Every renewal
/// written before the sequential settlement has a NULL state: the latest NULL row of an
/// account is its head with the stacked merged limits and stays NULL (the permanent marker
/// of a migrated grant), every earlier NULL row becomes <c>Consumed</c>, a pending
/// first-auth head is left alone with its deadline, and a row the sequential settlement
/// wrote is never touched. The timeline an account evaluates must not change, and a second
/// run must find nothing to do. The class uses a private catalog.
/// </summary>
[Trait(TestPrerequisite.Key, TestPrerequisite.Mssql)]
public class RenewalCohortBackfillTest : OutSourceLevelServiceInitializer
{
    private const string TestPackage = "CohortBackfill";

    private const byte Consumed = (byte)RenewalState.Consumed;

    private static string Password => PhotonBypass.Tools.PasswordHasher.Hash("Passw0rd1");

    private sealed record Grant(long? Traffic, short? Days, byte? State, bool FirstAuth = false);

    [Fact]
    public async Task Backfill_MarksEarlierLegacyRowsConsumed_KeepsEveryHead_AndChangesNoTimeline()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var provider = scope.ServiceProvider;
        var connection = provider.GetRequiredService<LocalDbContext>().Connection;
        var entitlements = provider.GetRequiredService<IAccountEntitlementService>();

        async Task RunShippedScript()
        {
            // the shipped script, exactly as deploy.sh runs it (Register above already
            // ran it once on the fresh catalog, before any renewal existed)
            var structure_dir = LocalDatabaseInitializer.ResolveSqlDirectory(
                provider.GetRequiredService<IConfiguration>()["LocalDatabaseOptions:StructureFilesPath"]);

            var script = DatabaseScriptPrepare.ReplaceDatabaseName(TestPackage,
                [await File.ReadAllTextAsync(Path.Combine(structure_dir, "Renewal.sql"))])[0];

            foreach (var batch in script.Split("GO").Where(batch => !string.IsNullOrWhiteSpace(batch)))
            {
                await connection.ExecuteAsync(batch);
            }
        }

        var gig = 1073741824L;

        // three stacked purchases under the merged policy: the last row carries the
        // stacked limits, the first two are spent
        var stacked_id = await SeedAccountAsync(connection, "cohort_stacked",
            new Grant(30 * gig, 30, null), new Grant(30 * gig, 30, null), new Grant(30 * gig, 30, null));

        // the head waits for its first authentication — its stored date is the deadline
        var waiting_id = await SeedAccountAsync(connection, "cohort_waiting",
            new Grant(30 * gig, 30, null), new Grant(30 * gig, 30, null, FirstAuth: true));

        // a sequential grant queued behind a legacy head by the phase-5 settlement
        var mixed_id = await SeedAccountAsync(connection, "cohort_mixed",
            new Grant(30 * gig, 30, null), new Grant(30 * gig, 30, null),
            new Grant(30 * gig, 30, (byte)RenewalState.Queued));

        // a single purchase: nothing earlier to mark
        var single_id = await SeedAccountAsync(connection, "cohort_single", new Grant(30 * gig, 30, null));

        var before_stacked = await entitlements.EvaluateAccount(stacked_id);
        var before_waiting = await entitlements.EvaluateAccount(waiting_id);
        var before_mixed = await entitlements.EvaluateAccount(mixed_id);

        await RunShippedScript();

        var states = (await connection.QueryAsync<(int AccountId, int Id, byte? State)>(@"
            select VpnAccountId as AccountId, Id, State
            from   Renewal
            where  VpnAccountId in @ids
            order  by VpnAccountId, Id",
            new { ids = new[] { stacked_id, waiting_id, mixed_id, single_id } }))
            .ToDictionary(row => (row.AccountId, row.Id), row => row.State);

        // the two spent purchases are consumed, the stacked head keeps its marker
        states.Keys.Where(key => key.AccountId == stacked_id).Should().HaveCount(3);
        states[(stacked_id, states.Keys.Where(key => key.AccountId == stacked_id).Min(key => key.Id))].Should().Be(Consumed);
        states[(stacked_id, states.Keys.Where(key => key.AccountId == stacked_id).Max(key => key.Id))].Should().BeNull();

        // the earlier purchase is consumed; the pending first-auth head is untouched
        var waiting_rows = states.Keys.Where(key => key.AccountId == waiting_id).OrderBy(key => key.Id).ToList();
        states[waiting_rows[0]].Should().Be(Consumed);
        states[waiting_rows[1]].Should().BeNull();

        // the legacy head stays NULL ahead of the sequential row, which is not touched
        var mixed_rows = states.Keys.Where(key => key.AccountId == mixed_id).OrderBy(key => key.Id).ToList();
        states[mixed_rows[0]].Should().Be(Consumed);
        states[mixed_rows[1]].Should().BeNull();
        states[mixed_rows[2]].Should().Be((byte)RenewalState.Queued);

        states.Should().ContainSingle(pair => pair.Key.AccountId == single_id)
            .Which.Value.Should().BeNull();

        // the deadlines the pending head stores survive the backfill
        (await connection.ExecuteScalarAsync<int?>(
            "select count(*) from Renewal where VpnAccountId = @id and FirstAuth = 1 and ActivationDate is null",
            new { id = waiting_id })).Should().Be(1);

        // --- the timeline is exactly what it was: same heads, same queues, nothing revived
        var after_stacked = await entitlements.EvaluateAccount(stacked_id);
        var after_waiting = await entitlements.EvaluateAccount(waiting_id);
        var after_mixed = await entitlements.EvaluateAccount(mixed_id);

        after_stacked.Current?.Id.Should().Be(before_stacked.Current?.Id);
        after_stacked.QueuedCount.Should().Be(before_stacked.QueuedCount);
        after_stacked.TailEndAt.Should().Be(before_stacked.TailEndAt);
        after_stacked.TailTrafficLeft.Should().Be(before_stacked.TailTrafficLeft);

        after_waiting.Current?.Id.Should().Be(before_waiting.Current?.Id);
        after_waiting.ActivationPending.Should().BeTrue();

        after_mixed.Current?.Id.Should().Be(before_mixed.Current?.Id);
        after_mixed.QueuedCount.Should().Be(before_mixed.QueuedCount);

        // the consumed rows never re-enter the timeline as grants
        after_stacked.Segments.Should().ContainSingle();
        after_mixed.Segments.Should().HaveCount(2);

        // --- idempotent: a second run finds nothing to do
        await RunShippedScript();

        (await connection.ExecuteScalarAsync<int>(
            "select count(*) from Renewal where State = @consumed",
            new { consumed = Consumed }))
            .Should().Be(4);
    }

    /// <summary>One panel user with one VPN account and the given grants, oldest first.</summary>
    private static async Task<int> SeedAccountAsync(
        System.Data.IDbConnection connection, string username, params Grant[] grants)
    {
        var account_id = await connection.ExecuteScalarAsync<int>("""
            if not exists (select 1 from Realm where Name = 'CohortRealm')
                insert into Realm (Name) values ('CohortRealm');

            insert into PanelUser (Username, Password, [Type]) values (@username, @password, 1);

            declare @user_id int = scope_identity();

            insert into VpnAccount (UserId, RealmId, Username, VpnPassword, Status)
            values (@user_id, (select top 1 Id from Realm where Name = 'CohortRealm'), @username, 'vpn', 0);

            select scope_identity();
            """, new { username, password = Password });

        var debit = await connection.ExecuteScalarAsync<int>("""
            insert into Wallet (UserId, Amount, Direction, [Status], Description)
            select  UserId, 100, 1, 2, @username
            from    VpnAccount where Id = @account_id;

            select cast(scope_identity() as int);
            """, new { username, account_id });

        foreach (var grant in grants)
        {
            await connection.ExecuteAsync("""
                insert into Renewal (VpnAccountId, TrafficLimit, TimeLimitInDays, State, FirstAuth,
                                     ExpirationDate, CumulativeTrafficLeft, WalletDebit)
                values (@account_id, @traffic, @days, @state, @first_auth, @expiry, @traffic, @debit);
                """, new
            {
                account_id,
                traffic = grant.Traffic,
                days = grant.Days,
                state = grant.State,
                first_auth = grant.FirstAuth,
                expiry = DateTime.Now.AddDays(20),
                debit,
            });
        }

        return account_id;
    }
}
