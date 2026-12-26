using Dapper;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using PhotonBypass.Test.Tools;

namespace PhotonBypass.Test.Facts.LocalDatabase;

/// <summary>
/// Real-database coverage of the first-auth read-back queries after Docs/50 D8 (2026-12-26):
/// the candidate is the pending first-auth HEAD — never the account's latest renewal and never
/// a queued grant — and the session fallback counts from the moment the grant reached the head
/// (<c>COALESCE(StartAt, Created)</c>). The class uses a private catalog.
/// </summary>
[Trait(TestPrerequisite.Key, TestPrerequisite.Mssql)]
public class FirstAuthReadBackQueryTest : OutSourceLevelServiceInitializer
{
    private const string TestPackage = "FirstAuthReadBack";

    private static string Password => PhotonBypass.Tools.PasswordHasher.Hash("Passw0rd1");

    [Fact]
    public async Task PendingHead_IsTheCandidate_AndTheSessionFloorIsTheHeadOpenMoment()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var provider = scope.ServiceProvider;
        var connection = provider.GetRequiredService<LocalDbContext>().Connection;
        var repo = provider.GetRequiredService<IRenewalRepository>();

        await connection.ExecuteAsync("""
            if not exists (select 1 from Realm where Name = 'ReadBackRealm')
                insert into Realm (Name) values ('ReadBackRealm');
            """);

        // a pending first-auth head with an ordinary grant queued behind it
        var (head_account, head_id) = await SeedAsync(connection, "rb_head_queued",
            (RenewalState.Active, true, null), (RenewalState.Queued, false, null));

        // an ordinary head with a first-auth grant queued behind it (the latest row)
        var (_, queued_fa_id) = await SeedAsync(connection, "rb_queued_fa",
            (RenewalState.Active, false, null), (RenewalState.Queued, true, null));

        // a first-auth grant promoted from the queue five days ago, still waiting
        var promoted_at = DateTime.Now.AddDays(-5);
        var (promoted_account, promoted_id) = await SeedAsync(connection, "rb_promoted",
            (RenewalState.Consumed, false, null), (RenewalState.Active, true, promoted_at));

        var pending = await repo.GetPendingFirstAuth();
        var pending_ids = pending.Select(row => row.RenewalId).ToList();

        pending_ids.Should().Contain(head_id, "the pending head is the candidate although it is not the latest renewal");
        pending_ids.Should().NotContain(queued_fa_id, "a queued first-auth grant is never a candidate");
        pending.Single(row => row.RenewalId == promoted_id).RenewalCreated
            .Should().BeCloseTo(promoted_at, TimeSpan.FromSeconds(1), "the floor is the head-open moment");

        // the promoted grant was bought 20 days ago; a session 10 days ago belongs to the
        // grant ahead of it, a session 2 days ago to the promoted grant
        await SeedSessionAsync(connection, promoted_account, "rb-before-promotion", DateTime.Now.AddDays(-10));
        await SeedSessionAsync(connection, promoted_account, "rb-after-promotion", DateTime.Now.AddDays(-2));
        await SeedSessionAsync(connection, head_account, "rb-head-session", DateTime.Now.AddDays(-1));

        var starts = await repo.GetFirstTrafficSessionStarts([promoted_id, head_id]);

        starts[promoted_id].Should().BeCloseTo(DateTime.Now.AddDays(-2), TimeSpan.FromSeconds(2),
            "the session before the promotion belongs to the previous grant");
        starts.Should().ContainKey(head_id);

        // the by-id read the correction uses
        (await repo.GetByIds([head_id, promoted_id])).Select(row => row.Id).Should().Equal(head_id, promoted_id);
        (await repo.GetByIds([])).Should().BeEmpty();
    }

    private static async Task<(int AccountId, int PendingOrLastId)> SeedAsync(
        System.Data.IDbConnection connection, string username,
        params (RenewalState State, bool FirstAuth, DateTime? StartAt)[] grants)
    {
        var account_id = await connection.ExecuteScalarAsync<int>("""
            insert into PanelUser (Username, Password, [Type]) values (@username, @password, 1);

            declare @user_id int = scope_identity();

            insert into VpnAccount (UserId, RealmId, Username, VpnPassword, Status)
            values (@user_id, (select top 1 Id from Realm where Name = 'ReadBackRealm'), @username, 'vpn', 0);

            select cast(scope_identity() as int);
            """, new { username, password = Password });

        var debit = await connection.ExecuteScalarAsync<int>("""
            insert into Wallet (UserId, Amount, Direction, [Status], Description)
            select  UserId, 100, 1, 2, @username
            from    VpnAccount where Id = @account_id;

            select cast(scope_identity() as int);
            """, new { username, account_id });

        var last_id = 0;

        foreach (var grant in grants)
        {
            last_id = await connection.ExecuteScalarAsync<int>("""
                insert into Renewal (VpnAccountId, TrafficLimit, TimeLimitInDays, SimultaneousUser, State, FirstAuth,
                                     StartAt, ExpirationDate, WalletDebit, Created)
                values (@account_id, 1073741824, 30, 2, @state, @first_auth, @start_at, @expiry, @debit, @created);

                select cast(scope_identity() as int);
                """, new
            {
                account_id,
                state = (byte)grant.State,
                first_auth = grant.FirstAuth,
                start_at = grant.StartAt,
                expiry = DateTime.Now.AddDays(14),
                debit,
                created = DateTime.Now.AddDays(-20),
            });

            // the candidate of interest is the first-auth row
            if (grant.FirstAuth) return (account_id, last_id);
        }

        return (account_id, last_id);
    }

    private static Task SeedSessionAsync(System.Data.IDbConnection connection, int account_id, string session_id, DateTime start)
    {
        return connection.ExecuteAsync("""
            insert into TrafficData (VpnAccountId, SessionId, StartSession, EndSession, DataIn, DataOut)
            values (@account_id, @session_id, @start, @start, 1, 1);
            """, new { account_id, session_id, start });
    }
}
