using Dapper;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using PhotonBypass.Test.Tools;

namespace PhotonBypass.Test.Facts.LocalDatabase;

/// <summary>
/// Real-database coverage of the transition service's two repository calls (Docs/50 D8,
/// phase 7): <c>GetLiveGrantAccountIds</c> answers exactly the accounts that hold a queued or
/// active sequential grant, and <c>StampGrants</c> writes only the columns the transition owns
/// — the state, a start not yet stamped, and a deadline only while the first-auth grant still
/// waits — never the usage truth another writer keeps on the same row. The class uses a
/// private catalog.
/// </summary>
[Trait(TestPrerequisite.Key, TestPrerequisite.Mssql)]
public class RenewalGrantStampTest : OutSourceLevelServiceInitializer
{
    private const string TestPackage = "GrantStamp";

    private static string Password => PhotonBypass.Tools.PasswordHasher.Hash("Passw0rd1");

    [Fact]
    public async Task LiveAccounts_AndColumnScopedStamps()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var provider = scope.ServiceProvider;
        var connection = provider.GetRequiredService<LocalDbContext>().Connection;
        var repo = provider.GetRequiredService<IRenewalRepository>();

        await connection.ExecuteAsync("""
            if not exists (select 1 from Realm where Name = 'StampRealm')
                insert into Realm (Name) values ('StampRealm');
            """);

        var legacy_only = await SeedAccountAsync(connection, "stamp_legacy", (null, null));
        var live = await SeedAccountAsync(connection, "stamp_live",
            (RenewalState.Active, DateTime.Now.AddDays(-3)), (RenewalState.Queued, null));
        var terminal_only = await SeedAccountAsync(connection, "stamp_terminal", (RenewalState.Consumed, null));

        // --- the working set: only the account with a queued or active sequential grant
        (await repo.GetLiveGrantAccountIds()).Should().ContainSingle().Which.Should().Be(live);
        (await repo.GetLiveGrantAccountIds()).Should().NotContain(legacy_only,
            "a legacy-only account (NULL states) never transitions");
        (await repo.GetLiveGrantAccountIds()).Should().NotContain(terminal_only,
            "a terminal grant is out of the timeline");

        var rows = (await connection.QueryAsync<(int Id, byte? State)>(@"
            select Id, State from Renewal where VpnAccountId = @id order by Id",
            new { id = live })).ToList();

        var head_id = rows[0].Id;
        var queued_id = rows[1].Id;

        // a usage writer keeps its truth on the head row, and the activation job has
        // stamped the activation of a first-auth grant — neither may be disturbed
        await connection.ExecuteAsync("""
            update Renewal
            set    TrafficUsed = 4321,
                   LastActiveTime = @active,
                   FirstAuth = 1,
                   ActivationDate = @activated,
                   ExpirationDate = @real_expiry
            where  Id = @head_id;
            """, new
        {
            head_id,
            active = DateTime.Now.AddMinutes(-5),
            activated = DateTime.Now.AddDays(-1),
            real_expiry = DateTime.Now.AddDays(29),
        });

        var start = DateTime.Now.AddDays(-3).AddHours(-1);

        // --- one stamp for the ended head, one for the grant that reached it
        var affected = await repo.StampGrants(
        [
            new GrantStamp(head_id, RenewalState.Active, RenewalState.Consumed, start, DateTime.Now.AddDays(13)),
            new GrantStamp(queued_id, RenewalState.Queued, RenewalState.Active, DateTime.Now, null, UsageAtStart: 4321),
        ]);

        affected.Should().BeEquivalentTo([head_id, queued_id]);

        var head = await connection.QuerySingleAsync<dynamic>(
            "select * from Renewal where Id = @id", new { id = head_id });
        var queued = await connection.QuerySingleAsync<dynamic>(
            "select * from Renewal where Id = @id", new { id = queued_id });

        ((byte?)head.State).Should().Be((byte)RenewalState.Consumed);
        ((DateTime?)head.StartAt).Should().BeCloseTo(start, TimeSpan.FromSeconds(1));

        // the activated grant's real expiry stands: a deadline is written only while it waits
        ((DateTime)head.ExpirationDate).Should().BeCloseTo(DateTime.Now.AddDays(29), TimeSpan.FromSeconds(1));
        // and the usage columns on the same row are exactly what the usage writer left
        ((long)head.TrafficUsed).Should().Be(4321L);
        ((DateTime)head.ActivationDate).Should().BeCloseTo(DateTime.Now.AddDays(-1), TimeSpan.FromSeconds(1));

        ((byte?)queued.State).Should().Be((byte)RenewalState.Active);
        ((DateTime?)queued.StartAt).Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(1));
        ((long?)queued.UsageAtStart).Should().Be(4321L, "the promotion stamps the usage offset");

        // --- conditional: the same promotion again finds the row already moved and changes nothing
        (await repo.StampGrants([new GrantStamp(queued_id, RenewalState.Queued, RenewalState.Active, DateTime.Now, null, 999)]))
            .Should().BeEmpty("a second stamper that raced the first one must not report the row");
        ((long?)(await connection.QuerySingleAsync<dynamic>(
            "select UsageAtStart from Renewal where Id = @id", new { id = queued_id })).UsageAtStart)
            .Should().Be(4321L, "an offset already stamped is kept");

        // --- the grant behind is a first-auth one that still waits: a start already
        // stamped is kept, and its deadline (counted from the real head-open moment) is written
        var waiting_start = (DateTime)queued.StartAt;

        await connection.ExecuteAsync("""
            update Renewal
            set    FirstAuth = 1,
                   ActivationDeadlineDays = 14,
                   ExpirationDate = @deadline
            where  Id = @queued_id;
            """, new { queued_id, deadline = DateTime.Now.AddDays(30) });

        (await repo.StampGrants([new GrantStamp(queued_id, RenewalState.Active, RenewalState.Active, DateTime.Now.AddDays(-99), DateTime.Now.AddDays(5))]))
            .Should().Equal(queued_id);

        var restamped = await connection.QuerySingleAsync<dynamic>(
            "select * from Renewal where Id = @id", new { id = queued_id });

        ((DateTime)restamped.StartAt).Should().Be(waiting_start, "coalesce keeps the first observed start");
        ((DateTime?)restamped.ActivationDate).Should().BeNull();
        ((DateTime)restamped.ExpirationDate).Should().BeCloseTo(DateTime.Now.AddDays(5), TimeSpan.FromSeconds(1),
            "while the first-auth grant waits, the stored date is its activation deadline");

        // --- nothing to stamp writes nothing
        (await repo.StampGrants([])).Should().BeEmpty();
    }

    /// <summary>One panel user, one VPN account and one renewal per state; a state of null is a legacy row.</summary>
    private static async Task<int> SeedAccountAsync(
        System.Data.IDbConnection connection, string username, params (RenewalState? State, DateTime? StartAt)[] grants)
    {
        var account_id = await connection.ExecuteScalarAsync<int>("""
            insert into PanelUser (Username, Password, [Type]) values (@username, @password, 1);

            declare @user_id int = scope_identity();

            insert into VpnAccount (UserId, RealmId, Username, VpnPassword, Status)
            values (@user_id, (select top 1 Id from Realm where Name = 'StampRealm'), @username, 'vpn', 0);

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
                insert into Renewal (VpnAccountId, TrafficLimit, TimeLimitInDays, State, ExpirationDate, WalletDebit)
                values (@account_id, 1073741824, 30, @state, @expiry, @debit);
                """, new { account_id, state = (byte?)grant.State, expiry = DateTime.Now.AddDays(20), debit });
        }

        return account_id;
    }
}
