using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using PhotonBypass.Test.Tools;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Facts.LocalDatabase;

/// <summary>
/// Real-database coverage of the Docs/40 migration (Docs/09 idempotent-batch
/// pattern): the guarded backfill of <c>PanelUser.[Type]</c> from the legacy
/// <c>Role</c>/<c>UserType</c>/<c>Owner</c> columns and the ownership CHECK
/// that lands after it. The test rewinds a private scenario table into its
/// pre-Docs/40 shape (the column and the CHECK dropped, legacy columns
/// populated) and then re-runs the shipped <c>PanelUser.sql</c> — the same
/// batch a production deployment executes. The schema mutation is why this
/// class carries its own catalog: it must never share one with a parallel
/// reader of the shared DbScenario package.
/// </summary>
[Trait(TestPrerequisite.Key, TestPrerequisite.Mssql)]
public class PanelUserTypeMigrationTest : OutSourceLevelServiceInitializer
{
    /// <summary>Private catalog — no seed folder, the test seeds its own rows.</summary>
    private const string TestPackage = "DbMigration";

    [Fact]
    public async Task Backfill_MapsTheLadder_AndTheCheckEnforcesOwnership()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var provider = scope.ServiceProvider;
        var connection = provider.GetRequiredService<LocalDbContext>().Connection;

        // --- rewind: the fresh table loses the Docs/40 artifacts and carries
        // the legacy columns again (the pre-Docs/40 production shape)
        await connection.ExecuteAsync("""
            alter table PanelUser drop constraint CK_PanelUser_Type_Owner;
            alter table PanelUser drop constraint DF_PanelUser_Type;
            alter table PanelUser drop column [Type];
            """);

        // legacy rows covering every backfill branch: the admin and the
        // manager from Role, a dependent from Owner, and two ownerless users
        // whose UserType bits differ — the backfill deliberately ignores them
        var password = PasswordHasher.Hash("Passw0rd1");

        await connection.ExecuteAsync("""
            insert into PanelUser (Username, Password, Owner, Role, UserType) values
                ('mig_admin',   @password, null, 2, 4),
                ('mig_manager', @password, null, 1, 4),
                ('mig_flagged', @password, null, 0, 4),
                ('mig_plain',   @password, null, 0, 0)
            """,
            new { password });

        await connection.ExecuteAsync("""
            insert into PanelUser (Username, Password, Owner, Role, UserType)
            select 'mig_owned', @password, Id, 0, 4 from PanelUser where Username = 'mig_manager'
            """,
            new { password });

        // the decision-6 report claims, as data invariants: no manager ever
        // carries an Owner (the CHECK below would reject that row on purpose)
        Assert.Equal(0, await connection.ExecuteScalarAsync<int>(
            "select count(*) from PanelUser where Role = 1 and Owner is not null"));

        // --- the migration: the shipped script, exactly as deploy.sh runs it
        // (the second execution of the same batch also proves its guards are
        // idempotent — Register above already ran it once on a fresh catalog)
        var structure_dir = LocalDatabaseInitializer.ResolveSqlDirectory(
            provider.GetRequiredService<IConfiguration>()["LocalDatabaseOptions:StructureFilesPath"]);

        var script = DatabaseScriptPrepare.ReplaceDatabaseName(TestPackage,
            [await File.ReadAllTextAsync(Path.Combine(structure_dir, "PanelUser.sql"))])[0];

        foreach (var batch in script.Split("GO").Where(batch => !string.IsNullOrWhiteSpace(batch)))
        {
            await connection.ExecuteAsync(batch);
        }

        // --- the backfill mapping (Docs/40 D6)
        var types = (await connection.QueryAsync<(string Username, byte Type)>(
                "select Username, [Type] from PanelUser"))
            .ToDictionary(row => row.Username, row => (PanelUserType)row.Type);

        Assert.Equal(PanelUserType.Admin, types["mig_admin"]);
        Assert.Equal(PanelUserType.Manager, types["mig_manager"]);
        Assert.Equal(PanelUserType.Dependent, types["mig_owned"]);
        Assert.Equal(PanelUserType.Customer, types["mig_flagged"]);
        Assert.Equal(PanelUserType.Customer, types["mig_plain"]);

        // --- the ownership rule: an owned non-dependent is rejected by the
        // CHECK, whichever write path attempts it
        var manager_id = await connection.ExecuteScalarAsync<int>(
            "select Id from PanelUser where Username = 'mig_manager'");

        var owned_non_dependent = Assert.ThrowsAsync<SqlException>(() => connection.ExecuteAsync(
            "insert into PanelUser (Username, Password, Owner, [Type]) values ('mig_bad', @password, @manager, 1)",
            new { password, manager = manager_id }));

        Assert.Equal(547, (await owned_non_dependent).Number); // CHECK constraint violation

        var promotion_of_owned = Assert.ThrowsAsync<SqlException>(() => connection.ExecuteAsync(
            "update PanelUser set [Type] = 1 where Username = 'mig_owned'"));

        Assert.Equal(547, (await promotion_of_owned).Number);
    }
}
