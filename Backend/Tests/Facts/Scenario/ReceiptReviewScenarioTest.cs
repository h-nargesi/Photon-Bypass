using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Mikrotik.Radius.Application;
using PhotonBypass.Portal.Requests;
using PhotonBypass.ServerBridge.Services;
using PhotonBypass.ServerBridge.Tik4net;
using PhotonBypass.Test.Initializer;
using System.Net.Http.Json;

namespace PhotonBypass.Test.Facts.Scenario;

/// <summary>
/// Admin receipt review over HTTP against the scenario host (Docs/15 review
/// phase, amended Docs/51 §3/§1.5): the queue, the image, approve, the
/// evidence rejection, and the rejection of an approved credit with the full
/// debt cascade — the purchase revoked, the VPN account blocked and disabled
/// on the User-Manager test router, renewal refused, and everything restored
/// by another approved receipt.
/// </summary>
public class ReceiptReviewScenarioTest(ProgramLevelInitializer.Factory factory) : HttpHandler(factory)
{
    // minimal valid JPEG (SOI + JFIF APP0 + EOI)
    private static byte[] JpegImage =>
    [
        0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01,
        0xFF, 0xD9,
    ];

    private static List<Dictionary<string, string?>> Rows(Dictionary<string, string?> page) => ParseItems(page);

    /// <summary>The class catalog is shared: pick this test's row out of the queue.</summary>
    private async Task<Dictionary<string, string?>> ReceiptRow(int code, string? status = null)
    {
        return Assert.Single(Rows(await Receipts(status)), r => r["code"] == code.ToString());
    }

    private async Task<int> RegisterTopUpReceipt(string username, string phone, int amount, byte[]? image = null)
    {
        await Register(username, phone);
        await Login(username, "Passw0rd1");

        var code = (await Pay(amount))!.Value;

        await RegisterReceipt(code, amount, image, image != null ? "receipt.jpg" : null, image != null ? "image/jpeg" : null,
            text: image == null ? "card-to-card 1234" : null);

        return code;
    }

    /// <summary>
    /// A fresh user pays cash first, the admin approves the receipt, and the
    /// counted credit buys a first plan through the wallet settlement — the
    /// purchase whose backing the later rejection of the approved credit
    /// revokes. The amount covers the Toman-era website price of the 50G
    /// purchase with a buffer (Docs/35) so the wallet settlement passes.
    /// </summary>
    private async Task<(string Username, int AccountId, int Price, int ReceiptCode)> BuyWithMoneyThatWillBeRejected(string username, string phone)
    {
        await Register(username, phone);
        await Login(username, "Passw0rd1");

        var receipt = (await Pay(200_000))!.Value;
        await RegisterReceipt(receipt, 200_000, text: "card-to-card 5678");

        await Login("admin", "admin");
        await ApproveReceipt(receipt);
        await Login(username, "Passw0rd1");

        var realm_id = int.Parse((await Realms()).Single(realm => realm["isSelectable"] == "True")["id"]!);
        var purchase = await NewAccount(null, realm_id, 1, 120, 50);
        var code = int.Parse(purchase["invoiceCode"]!);
        var price = int.Parse((await GetInvoice(code))["totalPrice"]!);

        await SettleWallet(code);

        var account = (await VpnAccounts()).Single();

        return (username, int.Parse(account["id"]!), price, receipt);
    }

    private async Task<VpnAccountStatus> AccountStatus(int account_id)
    {
        using var scope = ServiceProvider.CreateScope();

        return (await scope.ServiceProvider.GetRequiredService<IVpnAccountRepository>().GetAccount(account_id))!.Status;
    }

    private async Task<List<WalletEntity>> Debits(string username)
    {
        using var scope = ServiceProvider.CreateScope();

        var user = await scope.ServiceProvider.GetRequiredService<IPanelUserRepository>().GetUser(username);
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();

        Assert.NotNull(user);
        return (await wallet_repo.GetTransactions(user!.Id)).Where(w => w.Direction == BalanceDirection.Debit).ToList();
    }

    private async Task<bool> UserDisabledOnRouter(string vpn_username)
    {
        using var scope = ServiceProvider.CreateScope();

        var server = (await scope.ServiceProvider.GetRequiredService<IServerRepository>().GetAllActiveRadius())[0];
        var handler = scope.ServiceProvider.GetRequiredService<ITik4NetHandler>();

        using var connection = await handler.ConnectTo(server);

        return connection.GetUser(vpn_username)!.Disabled;
    }

    [Fact]
    public async Task Review_ApproveTopUp_MakesTheCreditFinal()
    {
        var code = await RegisterTopUpReceipt("rcv_user01", "61", 5_000);

        await Login("admin", "admin");

        // the default queue lists the unreviewed receipt with the payer's
        // counted balance — the Verifying 5000 is not in it (Docs/52 §0)
        var row = await ReceiptRow(code);
        Assert.Equal("rcv_user01", row["username"]);
        Assert.Equal("4", row["status"]);
        Assert.Equal("5000", row["payable"]);
        Assert.Equal("0", row["balance"]);
        Assert.Equal("False", row["hasImage"]);
        Assert.Equal("card-to-card 1234", row["receiptText"]);
        Assert.Equal("False", row["planNotDelivered"]);

        var result = await ApproveReceipt(code);

        Assert.Equal("رسید تایید شد.", result.Message);

        using (var scope = ServiceProvider.CreateScope())
        {
            var invoice = await scope.ServiceProvider.GetRequiredService<IInvoiceRepository>().GetByCode(code);
            var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();

            Assert.Equal(InvoiceStatus.Completed, invoice!.Status);
            Assert.Equal(5_000, await wallet_repo.GetBalance(invoice.UserId));
        }

        // reviewed once: every further review is refused, and the default queue moved on
        await ApproveReceipt(code, 4);
        await RejectReceipt(code, status_code: 4);
        Assert.DoesNotContain(Rows(await Receipts()), r => r["code"] == code.ToString());
        Assert.Equal("1", (await ReceiptRow(code, "all"))["status"]);
    }

    [Fact]
    public async Task Review_RejectApproved_RunsTheCascade_AndACreditUndoesIt()
    {
        var (username, account_id, price, receipt) = await BuyWithMoneyThatWillBeRejected("rcv_user02", "62");

        Assert.Equal(VpnAccountStatus.Active, await AccountStatus(account_id));
        Assert.False(await UserDisabledOnRouter(username));

        await Login("admin", "admin");

        // the purchase is delivered and paid; rejecting its approved credit
        // removes the money that backed it (Docs/51 §1.5)
        var result = await RejectApproved(receipt);

        Assert.Equal("اعتبار تاییدشده رد شد. 1 خرید باطل شد. 1 اکانت مسدود شد.", result.Message);

        // D1/D3/D4: the purchase is revoked (still counted), the account is
        // blocked and disabled on the dataplane
        Assert.Equal(VpnAccountStatus.Blocked, await AccountStatus(account_id));
        Assert.True(await UserDisabledOnRouter(username));
        Assert.Equal(BalanceStatus.Rejected, Assert.Single(await Debits(username)).Status);

        using (var scope = ServiceProvider.CreateScope())
        {
            var user = await scope.ServiceProvider.GetRequiredService<IPanelUserRepository>().GetUser(username);
            Assert.Equal(-price, await scope.ServiceProvider.GetRequiredService<IWalletRepository>().GetBalance(user!.Id));
        }

        // D11: the blocked account cannot renew until the debt is settled
        await Login(username, "Passw0rd1");
        var refusal = (await CheckResponse<object>(await Client.PostAsJsonAsync("/api/plan/renewal",
            new RenewalRequest { AccountId = account_id, SimultaneousUserCount = 1, Days = 120, Gigabytes = 50 }), 4))!;
        Assert.Contains("بدهی", refusal.Message);

        // the manual toggle cannot lift or set the block either (D4)
        await Login("admin", "admin");
        await UserSetAccountStatus(account_id, VpnAccountStatus.Active, 4);
        await UserSetAccountStatus(account_id, VpnAccountStatus.Blocked, 4);
        Assert.Equal(VpnAccountStatus.Blocked, await AccountStatus(account_id));

        // D6: real money restores the purchase and opens the account — the
        // user pays again and the approved receipt covers the rejected
        // purchase price (Toman era, Docs/35)
        await Login(username, "Passw0rd1");

        var repair = (await Pay(200_000))!.Value;
        await RegisterReceipt(repair, 200_000, text: "card-to-card 9012");

        await Login("admin", "admin");
        await ApproveReceipt(repair);

        Assert.Equal(VpnAccountStatus.Active, await AccountStatus(account_id));
        Assert.False(await UserDisabledOnRouter(username));
        Assert.Equal(BalanceStatus.Completed, Assert.Single(await Debits(username)).Status);

        using (var scope = ServiceProvider.CreateScope())
        {
            var user = await scope.ServiceProvider.GetRequiredService<IPanelUserRepository>().GetUser(username);
            Assert.Equal(200_000 - price, await scope.ServiceProvider.GetRequiredService<IWalletRepository>().GetBalance(user!.Id));
        }

        // and the renewal works again
        await Login(username, "Passw0rd1");
        var renewal = await Renewal(account_id, 1, 120, 50);
        Assert.NotNull(renewal["invoiceCode"]);
    }

    [Fact]
    public async Task Review_IsAdminOnly()
    {
        var code = await RegisterTopUpReceipt("rcv_user03", "63", 1_000);

        // the payer
        await Receipts(status_code: 403);
        await ApproveReceipt(code, 403);
        await RejectReceipt(code, status_code: 403);
        await RejectApproved(code, status_code: 403);
        await CheckResponse(await ReceiptImage(code), 403);

        // a manager
        await InsertAccount("rcv_manager", PanelUserType.Manager);
        await Login("rcv_manager", "Passw0rd1");
        await Receipts(status_code: 403);
        await RejectReceipt(code, status_code: 403);

        await Login("admin", "admin");
        var row = await ReceiptRow(code);
        Assert.Equal("4", row["status"]);
    }

    [Fact]
    public async Task ReceiptImage_IsServedWithItsSniffedContentType()
    {
        var image_code = await RegisterTopUpReceipt("rcv_user04", "64", 1_000, JpegImage);
        var text_code = await RegisterTopUpReceipt("rcv_user05", "65", 1_000);

        await Login("admin", "admin");

        using (var response = await ReceiptImage(image_code))
        {
            Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(JpegImage, await response.Content.ReadAsByteArrayAsync());
        }

        await CheckResponse(await ReceiptImage(text_code), 4);
        await CheckResponse(await ReceiptImage(999_999), 4);
    }

    [Fact]
    public async Task Receipts_FilterAndPaging()
    {
        var approved = await RegisterTopUpReceipt("rcv_user06", "66", 1_000);
        var rejected = await RegisterTopUpReceipt("rcv_user07", "67", 1_000);
        var pending_review = await RegisterTopUpReceipt("rcv_user08", "68", 1_000);

        await Login("admin", "admin");
        await ApproveReceipt(approved);
        await RejectReceipt(rejected);

        // default = the unreviewed queue; every filter carries its own status only
        Assert.Equal("4", (await ReceiptRow(pending_review))["status"]);
        Assert.Equal("1", (await ReceiptRow(approved, "1"))["status"]);
        Assert.Equal("2", (await ReceiptRow(rejected, "2"))["status"]);

        Assert.All(Rows(await Receipts()), r => Assert.Equal("4", r["status"]));
        Assert.All(Rows(await Receipts("1")), r => Assert.Equal("1", r["status"]));
        Assert.All(Rows(await Receipts("2")), r => Assert.Equal("2", r["status"]));
        Assert.NotEmpty(Rows(await Receipts("all")));

        await Receipts("999", status_code: 4);
        await Receipts("bogus", status_code: 4);
        await Receipts(page: 0, status_code: 4);
    }
}
