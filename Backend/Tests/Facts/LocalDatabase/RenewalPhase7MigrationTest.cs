using Dapper;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using PhotonBypass.Test.Tools;

namespace PhotonBypass.Test.Facts.LocalDatabase;

/// <summary>
/// Real-database coverage of the Docs/50 phase-7 columns (2026-12-26) — the guarded block of
/// the shipped <c>Renewal.sql</c>, run exactly as deploy.sh runs it: every non-terminal row
/// is backfilled <c>AppliedAt = Created</c> (the previous release pushed every purchase at
/// settlement), a sequential head gets the usage offset that preserves its current usage, a
/// terminal row gets neither, and a second run changes nothing. The class uses a private catalog.
/// </summary>
[Trait(TestPrerequisite.Key, TestPrerequisite.Mssql)]
public class RenewalPhase7MigrationTest : OutSourceLevelServiceInitializer
{
    private const string TestPackage = "Phase7Migration";

    private static string Password => PhotonBypass.Tools.PasswordHasher.Hash("Passw0rd1");

    [Fact]
    public async Task Backfill_StampsAppliedAt_AndTheHeadOffset_Idempotently()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var provider = scope.ServiceProvider;
        var connection = provider.GetRequiredService<LocalDbContext>().Connection;

        async Task RunShippedScript()
        {
            var structure_dir = LocalDatabaseInitializer.ResolveSqlDirectory(
                provider.GetRequiredService<IConfiguration>()["LocalDatabaseOptions:StructureFilesPath"]);

            var script = DatabaseScriptPrepare.ReplaceDatabaseName(TestPackage,
                [await File.ReadAllTextAsync(Path.Combine(structure_dir, "Renewal.sql"))])[0];

            foreach (var batch in script.Split("GO").Where(batch => !string.IsNullOrWhiteSpace(batch)))
            {
                await connection.ExecuteAsync(batch);
            }
        }

        // an x-ui-shaped sequential head: its own usage sits in TrafficUsed, the account
        // total in TrafficData is larger (a seeded baseline), so the offset is the difference
        var created = DateTime.Now.AddDays(-3);
        var (account_id, head_id, consumed_id) = await SeedAsync(connection, "p7_head", created);

        await connection.ExecuteAsync("""
            update Renewal set AppliedAt = null, UsageAtStart = null where VpnAccountId = @account_id;
            update Renewal set TrafficUsed = 300 where Id = @head_id;

            insert into TrafficData (VpnAccountId, SessionId, StartSession, EndSession, DataIn, DataOut)
            values (@account_id, 'p7-usage', @created, @created, 500, 500);
            """, new { account_id, head_id, created });

        await RunShippedScript();

        var head = await connection.QuerySingleAsync<dynamic>("select * from Renewal where Id = @head_id", new { head_id });
        var consumed = await connection.QuerySingleAsync<dynamic>("select * from Renewal where Id = @consumed_id", new { consumed_id });

        ((DateTime?)head.AppliedAt).Should().BeCloseTo(created, TimeSpan.FromSeconds(1));
        ((long?)head.UsageAtStart).Should().Be(700, "the offset keeps the head's own usage at TrafficUsed");
        ((DateTime?)consumed.AppliedAt).Should().BeNull("a terminal row is never pushed again");
        ((long?)consumed.UsageAtStart).Should().BeNull();

        // a second run finds nothing to change
        await connection.ExecuteAsync("update Renewal set TrafficUsed = 999 where Id = @head_id", new { head_id });
        await RunShippedScript();

        var again = await connection.QuerySingleAsync<dynamic>("select UsageAtStart from Renewal where Id = @head_id", new { head_id });
        ((long?)again.UsageAtStart).Should().Be(700);
    }

    private static async Task<(int AccountId, int HeadId, int ConsumedId)> SeedAsync(
        System.Data.IDbConnection connection, string username, DateTime created)
    {
        var account_id = await connection.ExecuteScalarAsync<int>("""
            insert into PanelUser (Username, Password, [Type]) values (@username, @password, 1);

            declare @user_id int = scope_identity();

            if not exists (select 1 from Realm where Name = 'Phase7Realm')
                insert into Realm (Name) values ('Phase7Realm');

            insert into VpnAccount (UserId, RealmId, Username, VpnPassword, Status)
            values (@user_id, (select top 1 Id from Realm where Name = 'Phase7Realm'), @username, 'vpn', 0);

            select cast(scope_identity() as int);
            """, new { username, password = Password });

        var debit = await connection.ExecuteScalarAsync<int>("""
            insert into Wallet (UserId, Amount, Direction, [Status], Description)
            select  UserId, 100, 1, 2, @username
            from    VpnAccount where Id = @account_id;

            select cast(scope_identity() as int);
            """, new { username, account_id });

        var consumed_id = await connection.ExecuteScalarAsync<int>("""
            insert into Renewal (VpnAccountId, TrafficLimit, TimeLimitInDays, State, WalletDebit, Created)
            values (@account_id, 1073741824, 30, @consumed, @debit, @created);
            select cast(scope_identity() as int);
            """, new { account_id, consumed = (byte)RenewalState.Consumed, debit, created = created.AddDays(-30) });

        var head_id = await connection.ExecuteScalarAsync<int>("""
            insert into Renewal (VpnAccountId, TrafficLimit, TimeLimitInDays, State, WalletDebit, Created)
            values (@account_id, 1073741824, 30, @active, @debit, @created);
            select cast(scope_identity() as int);
            """, new { account_id, active = (byte)RenewalState.Active, debit, created });

        return (account_id, head_id, consumed_id);
    }
}
