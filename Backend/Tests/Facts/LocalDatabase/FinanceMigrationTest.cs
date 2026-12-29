using Dapper;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using PhotonBypass.Test.Tools;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Facts.LocalDatabase;

/// <summary>
/// Real-database coverage of the finance Phase 1 migrations (Docs/56, the
/// Docs/55 §5 fixtures): the guarded blocks of <c>Invoice.sql</c>,
/// <c>UserGroup.sql</c> and <c>PanelUser.sql</c> run on rewound, seeded
/// old-shape rows exactly as a production deployment runs them, and a second
/// run proves the guards are idempotent. Each test owns the catalog: the
/// schema mutations must never share one with a parallel reader.
/// </summary>
[Trait(TestPrerequisite.Key, TestPrerequisite.Mssql)]
public class FinanceMigrationTest : OutSourceLevelServiceInitializer
{
    /// <summary>Private catalog — no seed folder, the tests seed their own rows.</summary>
    private const string TestPackage = "FinanceMigration";

    private static string Password => PasswordHasher.Hash("Passw0rd1");

    // InvoiceStatus literals: Pending=0, Completed=1, Failed=2, Canceled=3, Verifying=4.
    // PurchaseOutcome: Delivered=0. InvoiceKind: TopUp=1, Plan=2.
    // Wallet Direction: Debit=-1, Credit=1. BalanceStatus: Completed=1, Verifying=4.

    [Fact]
    public async Task F1_BoundaryVerifyingResidual_AutoCompletesWithoutNewRows()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var connection = Connection(scope);

        await RewindInvoiceAsync(connection);

        // the boundary residual a receipt submitted right before the deploy
        // leaves behind: a Plan invoice in Verifying whose renewal already ran
        // (its Verifying credit row paid a renewal — the master shape, State NULL)
        var user_id = await SeedUserAsync(connection, "fin_f1");
        var credit_id = await SeedWalletRowAsync(connection, user_id, 300, 1, 4, invoice_code: null);
        var plan_code = await SeedInvoiceAsync(connection, user_id, kind: 2, status: 4, payable: 300, credit_id);

        await SeedRenewalAsync(connection, user_id, credit_id);

        // and a TopUp invoice in Verifying with its own credit row
        var topup_credit = await SeedWalletRowAsync(connection, user_id, 500, 1, 4, invoice_code: null);
        var topup_code = await SeedInvoiceAsync(connection, user_id, kind: 1, status: 4, payable: 500, topup_credit);

        var wallet_rows_before = await connection.ExecuteScalarAsync<int>("select count(*) from Wallet");

        await RunShippedScriptAsync(scope, "Invoice.sql");

        // the plan invoice completed with its outcome stamped so the new
        // approval path never re-runs the purchase; the top-up just completed
        var plan = await connection.QuerySingleAsync<(int Status, int? Outcome)>(
            "select Status, PurchaseOutcome from Invoice where Code = @code", new { code = plan_code });

        plan.Status.Should().Be(1);
        plan.Outcome.Should().Be(0);

        var topup = await connection.QuerySingleAsync<(int Status, int? Outcome)>(
            "select Status, PurchaseOutcome from Invoice where Code = @code", new { code = topup_code });

        topup.Status.Should().Be(1);
        topup.Outcome.Should().BeNull();

        // the residual credits flipped to Completed; no rows were created
        (await connection.ExecuteScalarAsync<int>(
            "select count(*) from Wallet where Id in @ids and Status = 1", new { ids = new[] { credit_id, topup_credit } }))
            .Should().Be(2);
        (await connection.ExecuteScalarAsync<int>("select count(*) from Wallet")).Should().Be(wallet_rows_before);

        // the master-shaped renewal keeps its NULL state (the migrated marker)
        (await connection.ExecuteScalarAsync<int?>(
            "select State from Renewal where WalletCredit = @credit", new { credit = credit_id }))
            .Should().BeNull();

        // idempotent: a second run finds nothing to do
        await RunShippedScriptAsync(scope, "Invoice.sql");

        (await connection.ExecuteScalarAsync<int>(
            "select count(*) from Invoice where Status = 4")).Should().Be(0);
        (await connection.ExecuteScalarAsync<int>(
            "select count(*) from Invoice where PurchaseOutcome = 0")).Should().Be(1);
        (await connection.ExecuteScalarAsync<int>("select count(*) from Wallet")).Should().Be(wallet_rows_before);
    }

    [Fact]
    public async Task F2_NeverSettledCanceledInvoice_StaysExactlyAsItIs()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var connection = Connection(scope);

        await RewindInvoiceAsync(connection);

        var user_id = await SeedUserAsync(connection, "fin_f2");
        var code = await SeedInvoiceAsync(connection, user_id, kind: 2, status: 3, payable: 120, wallet_credit_id: null);

        await RunShippedScriptAsync(scope, "Invoice.sql");

        var invoice = await connection.QuerySingleAsync<(int Status, int? Outcome, int? Amount)>(
            "select Status, PurchaseOutcome, ReceiptAmount from Invoice where Code = @code", new { code });

        invoice.Status.Should().Be(3);
        invoice.Outcome.Should().BeNull();
        invoice.Amount.Should().BeNull();

        (await connection.ExecuteScalarAsync<int>(
            "select count(*) from Wallet where UserId = @user_id", new { user_id })).Should().Be(0);
    }

    [Fact]
    public async Task F3_InvoiceLessLegacyRows_StayCountedAndUntouched()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var connection = Connection(scope);

        await RewindInvoiceAsync(connection);

        var user_id = await SeedUserAsync(connection, "fin_f3");

        await SeedWalletRowAsync(connection, user_id, 1_000, 1, 1, invoice_code: null);
        await SeedWalletRowAsync(connection, user_id, 700, -1, 1, invoice_code: null);

        await RunShippedScriptAsync(scope, "Invoice.sql");

        // the migration-cohort history: no status flip, no code retrofit
        var rows = (await connection.QueryAsync<(int Amount, int Status, int? InvoiceCode)>(
                "select Amount, Status, InvoiceCode from Wallet where UserId = @user_id order by Id", new { user_id }))
            .ToList();

        rows.Should().HaveCount(2);
        rows.Should().OnlyContain(row => row.Status == 1 && row.InvoiceCode == null);
    }

    [Fact]
    public async Task F4_NullGroupThreshold_BackfillsToZeroAndBecomesMandatory()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var connection = Connection(scope);

        // rewind the fresh table into its pre-finance shape: nullable, no
        // default, and the NULL-allowing check — then empty the threshold
        await connection.ExecuteAsync("""
            alter table UserGroup drop constraint CK_UserGroup_Threshold;
            alter table UserGroup drop constraint DF_UserGroup_Threshold;
            alter table UserGroup alter column Threshold INT NULL;
            update UserGroup set Threshold = NULL;
            """);

        await RunShippedScriptAsync(scope, "UserGroup.sql");

        // every pre-existing NULL threshold became the default floor 0
        (await connection.ExecuteScalarAsync<int>(
            "select count(*) from UserGroup where Threshold = 0")).Should().Be(1);

        // the column is NOT NULL and the plain <= 0 check is in force
        var null_insert = Assert.ThrowsAsync<SqlException>(() => connection.ExecuteAsync(
            "insert into UserGroup (Code, Title, Threshold) values ('fin_null', N'گروه', NULL)"));

        (await null_insert).Number.Should().Be(515);

        var positive_insert = Assert.ThrowsAsync<SqlException>(() => connection.ExecuteAsync(
            "insert into UserGroup (Code, Title, Threshold) values ('fin_pos', N'گروه', 5)"));

        (await positive_insert).Number.Should().Be(547);

        // the seed insert still relies on the default (no threshold column)
        await connection.ExecuteAsync(
            "insert into UserGroup (Code, Title) values ('fin_def', N'گروه')");

        (await connection.ExecuteScalarAsync<int>(
            "select Threshold from UserGroup where Code = 'fin_def'")).Should().Be(0);
    }

    [Fact]
    public async Task F6_HistoricalApprovedReceipt_StaysCompletedWithOutcomeUnset()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var connection = Connection(scope);

        await RewindInvoiceAsync(connection);

        // the 78-invoice production cohort: invoice Completed, its credit
        // Completed, the renewal delivered — the block must not stamp it
        var user_id = await SeedUserAsync(connection, "fin_f6");
        var credit_id = await SeedWalletRowAsync(connection, user_id, 300, 1, 1, invoice_code: null);
        var code = await SeedInvoiceAsync(connection, user_id, kind: 2, status: 1, payable: 300, credit_id);

        await SeedRenewalAsync(connection, user_id, credit_id);

        await RunShippedScriptAsync(scope, "Invoice.sql");

        var invoice = await connection.QuerySingleAsync<(int Status, int? Outcome)>(
            "select Status, PurchaseOutcome from Invoice where Code = @code", new { code });

        invoice.Status.Should().Be(1);
        invoice.Outcome.Should().BeNull();

        (await connection.ExecuteScalarAsync<int>(
            "select Status from Wallet where Id = @id", new { id = credit_id })).Should().Be(1);
    }

    [Fact]
    public async Task F7_InertReceiptHalfStates_AreUntouchedByEveryGuardedBlock()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var connection = Connection(scope);

        await RewindInvoiceAsync(connection);

        // the Docs/55 V4/V5 shapes: a Completed invoice that carries a receipt
        // (ReceiptAt set) but has no credit row, no debit and no renewal
        var user_id = await SeedUserAsync(connection, "fin_f7");

        var topup_code = await SeedInvoiceAsync(connection, user_id, kind: 1, status: 1, payable: 300, wallet_credit_id: null,
            with_receipt: true);
        var plan_code = await SeedInvoiceAsync(connection, user_id, kind: 2, status: 1, payable: 180, wallet_credit_id: null,
            with_receipt: true);

        await RunShippedScriptAsync(scope, "Invoice.sql");

        foreach (var code in new[] { topup_code, plan_code })
        {
            var invoice = await connection.QuerySingleAsync<(int Status, int? Outcome, int? Amount, DateTime? ReceiptAt)>(
                "select Status, PurchaseOutcome, ReceiptAmount, ReceiptAt from Invoice where Code = @code", new { code });

            invoice.Status.Should().Be(1);
            invoice.Outcome.Should().BeNull();
            invoice.Amount.Should().BeNull();
            invoice.ReceiptAt.Should().NotBeNull();
        }

        (await connection.ExecuteScalarAsync<int>(
            "select count(*) from Wallet where UserId = @user_id", new { user_id })).Should().Be(0);
    }

    [Fact]
    public async Task ReceiptAmount_MustEqualPayable_WhenSet()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var connection = Connection(scope);

        var user_id = await SeedUserAsync(connection, "fin_amount");

        // null stays legal (historical reviewed receipts keep no amount)
        var code = await SeedInvoiceAsync(connection, user_id, kind: 1, status: 0, payable: 400, wallet_credit_id: null);

        var mismatch = Assert.ThrowsAsync<SqlException>(() => connection.ExecuteAsync(
            "update Invoice set ReceiptAmount = 399 where Code = @code", new { code }));

        (await mismatch).Number.Should().Be(547);

        await connection.ExecuteAsync(
            "update Invoice set ReceiptAmount = 400 where Code = @code", new { code });

        (await connection.ExecuteScalarAsync<int?>(
            "select ReceiptAmount from Invoice where Code = @code", new { code })).Should().Be(400);
    }

    [Fact]
    public async Task PersonalThreshold_LandsNullableAndBounded()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<LocalDatabaseInitializer>(TestPackage, this);

        var connection = Connection(scope);

        // rewind: the fresh install already carries the column, so drop it and
        // let the guarded block of PanelUser.sql add it back over live rows
        await connection.ExecuteAsync("""
            if exists (select * from sys.check_constraints where name = 'CK_PanelUser_PersonalThreshold')
                alter table PanelUser drop constraint CK_PanelUser_PersonalThreshold;
            if col_length('PanelUser', 'PersonalThreshold') is not null
                alter table PanelUser drop column PersonalThreshold;
            """);

        var user_id = await SeedUserAsync(connection, "fin_personal");

        await RunShippedScriptAsync(scope, "PanelUser.sql");

        // existing rows stay NULL (inherit the group floor), a set value must
        // be <= 0, and the column survives the guarded re-add
        (await connection.ExecuteScalarAsync<int?>(
            "select PersonalThreshold from PanelUser where Id = @user_id", new { user_id })).Should().BeNull();

        var positive = Assert.ThrowsAsync<SqlException>(() => connection.ExecuteAsync(
            "update PanelUser set PersonalThreshold = 5 where Id = @user_id", new { user_id }));

        (await positive).Number.Should().Be(547);

        await connection.ExecuteAsync(
            "update PanelUser set PersonalThreshold = -500 where Id = @user_id", new { user_id });

        (await connection.ExecuteScalarAsync<int?>(
            "select PersonalThreshold from PanelUser where Id = @user_id", new { user_id })).Should().Be(-500);
    }

    /// <summary>Rewinds the fresh invoice table into its pre-finance shape.</summary>
    private static async Task RewindInvoiceAsync(System.Data.IDbConnection connection)
    {
        await connection.ExecuteAsync("""
            if exists (select * from sys.check_constraints where name = 'CK_Invoice_ReceiptAmount')
                alter table Invoice drop constraint CK_Invoice_ReceiptAmount;
            if col_length('Invoice', 'PurchaseOutcome') is not null
                alter table Invoice drop column PurchaseOutcome;
            if col_length('Invoice', 'ReceiptAmount') is not null
                alter table Invoice drop column ReceiptAmount;
            """);
    }

    private static async Task<int> SeedUserAsync(System.Data.IDbConnection connection, string username)
    {
        return await connection.ExecuteScalarAsync<int>("""
            insert into PanelUser (Username, Password, [Type]) values (@username, @password, 1);
            select cast(scope_identity() as int);
            """, new { username, password = Password });
    }

    /// <summary>Inserts an invoice and returns its code; links the credit row when given.</summary>
    private static async Task<int> SeedInvoiceAsync(System.Data.IDbConnection connection, int user_id,
        int kind, int status, int payable, int? wallet_credit_id, bool with_receipt = false)
    {
        var code = await connection.ExecuteScalarAsync<int>("select next value for InvoiceSequence");

        await connection.ExecuteAsync("""
            insert into Invoice (Code, UserId, Kind, Title, TotalPrice, WalletDeduction, Payable, Status, ReceiptText, ReceiptAt)
            values (@code, @user_id, @kind, @title, @payable, 0, @payable, @status, @receipt_text, @receipt_at);
            """,
            new
            {
                code,
                user_id,
                kind,
                title = "T-" + kind,
                payable,
                status,
                receipt_text = with_receipt ? "legacy receipt" : null,
                receipt_at = with_receipt ? DateTime.Now : (DateTime?)null,
            });

        if (wallet_credit_id is { } credit_id)
        {
            await connection.ExecuteAsync(
                "update Wallet set InvoiceCode = @code where Id = @credit_id",
                new { code, credit_id });
        }

        return code;
    }

    private static async Task<int> SeedWalletRowAsync(System.Data.IDbConnection connection, int user_id,
        int amount, int direction, int status, int? invoice_code)
    {
        return await connection.ExecuteScalarAsync<int>("""
            insert into Wallet (UserId, Amount, Direction, Status, Description, InvoiceCode)
            values (@user_id, @amount, @direction, @status, 'fixture', @invoice_code);
            select cast(scope_identity() as int);
            """, new { user_id, amount, direction, status, invoice_code });
    }

    /// <summary>A master-shaped renewal row (no State — the migrated marker), paid by the given credit row.</summary>
    private static async Task SeedRenewalAsync(System.Data.IDbConnection connection, int user_id, int credit_id)
    {
        var debit_id = await SeedWalletRowAsync(connection, user_id, 300, -1, 1, invoice_code: null);

        // one account per user keeps the shared catalog's unique username
        await connection.ExecuteAsync("""
            if not exists (select 1 from Realm where Name = 'FinanceRealm')
                insert into Realm (Name) values ('FinanceRealm');

            insert into VpnAccount (UserId, RealmId, Username, VpnPassword, Status)
            select @user_id, (select top 1 Id from Realm where Name = 'FinanceRealm'), 'fin_acc_' + cast(@user_id as varchar(10)), 'vpn', 0;

            insert into Renewal (VpnAccountId, SimultaneousUser, TimeLimitInDays, WalletDebit, WalletCredit, ExpirationDate)
            select Id, 1, 30, @debit_id, @credit_id, dateadd(day, 20, getdate())
            from VpnAccount where UserId = @user_id;
            """, new { user_id, credit_id, debit_id });
    }

    /// <summary>The shipped script, exactly as deploy.sh runs it (Register above already ran it once on the fresh catalog).</summary>
    private static async Task RunShippedScriptAsync(IServiceScope scope, string file_name)
    {
        var provider = scope.ServiceProvider;
        var connection = provider.GetRequiredService<LocalDbContext>().Connection;

        var structure_dir = LocalDatabaseInitializer.ResolveSqlDirectory(
            provider.GetRequiredService<IConfiguration>()["LocalDatabaseOptions:StructureFilesPath"]);

        var script = DatabaseScriptPrepare.ReplaceDatabaseName(TestPackage,
            [await File.ReadAllTextAsync(Path.Combine(structure_dir, file_name))])[0];

        foreach (var batch in script.Split("GO").Where(batch => !string.IsNullOrWhiteSpace(batch)))
        {
            await connection.ExecuteAsync(batch);
        }
    }

    private static System.Data.IDbConnection Connection(IServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<LocalDbContext>().Connection;
}
