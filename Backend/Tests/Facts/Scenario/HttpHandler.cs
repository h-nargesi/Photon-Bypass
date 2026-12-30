using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Portal.Requests;
using PhotonBypass.Result;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockServerBridge;
using PhotonBypass.Tools;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhotonBypass.Test.Facts.Scenario;

[Trait(TestPrerequisite.Key, TestPrerequisite.Vm)]
public partial class HttpHandler(ProgramLevelInitializer.Factory factory) : ProgramLevelInitializer(factory)
{
    protected async Task Register(string username, string phone, 
        string password = "Passw0rd1", string firstname = "fname", string lastname = "lname", int status = 2)
    {
        var response = await Client.PostAsJsonAsync("/api/auth/register", new RegisterModel
        {
            Firstname = firstname,
            Lastname = lastname,
            Mobile = $"+9891212345{phone}",
            Email = $"{username}@gmail.com",
            Username = username,
            Password = password,
        });
        await CheckResponse(response, status);
    }

    protected async Task Login(string username, string password, int status = 2)
    {
        var response = await Client.PostAsJsonAsync("/api/auth/token", new TokenRequest
        {
            Username = username,
            Password = password,
        });
        var token = await CheckResponseObject(response, status);
        if (status == 2) SetToken(token);
    }

    protected async Task<Dictionary<string, string?>> GetUser(int status = 2)
    {
        var response = await Client.GetAsync("/api/account/get-user");
        return await CheckResponseObject(response, status);
    }

    protected async Task<Dictionary<string, string?>> FullInfo(int status = 2)
    {
        var response = await Client.GetAsync("/api/account/full-info");
        return await CheckResponseObject(response, status);
    }

    protected async Task<Dictionary<string, string?>> FullInfo(string taget, int status = 2)
    {
        var response = await Client.GetAsync($"/api/account/full-info?target={taget}");
        return await CheckResponseObject(response, status);
    }

    protected async Task EditUser(string username, Dictionary<string, string?> user, int status = 2)
    {
        // /api/account/edit-user
        user["firstname"] = "first-name";
        user["lastname"] = "last-name";
        var response = await Client.PostAsJsonAsync($"/api/account/edit-user?target={username}", new EditUserModel
        {
            Email = user["email"],
            Firstname = user["firstname"],
            Lastname = user["lastname"],
            Mobile = user["mobile"],
        });
        await CheckResponse(response, status);
    }

    protected async Task ChangePass(string token, string password, int status = 2)
    {
        var response = await Client.PostAsJsonAsync("/api/account/change-pass", new ChangePasswordRequest
        {
            Token = token,
            Password = password,
        });
        await CheckResponse(response, status);
    }

    protected async Task<string> ForgetPass(string username, int status = 2)
    {
       var code = string.Empty;
        var email_srv = ServiceProvider.GetRequiredService<EmailHandlerMoq>();
        email_srv.OnSend += message =>
        {
            var match = CodeSelector().Match(message.HtmlBody ?? string.Empty);
            Assert.True(match.Success);
            code = match.Groups[1].Value;
        };

        var response = await Client.PostAsJsonAsync("/api/auth/forget-pass", new ResetPasswordRequest
        {
            EmailMobile = $"{username}@gmail.com",
        });
        await CheckResponse(response, status);

        return code;
    }

    protected async Task ResetPass(string code, string password, int status = 2)
    {
       var response = await Client.PostAsJsonAsync("/api/auth/reset-pass", new ChangePasswordRequest
       {
           Token = code,
           Password = password,
       });
       await CheckResponse(response, status);
    }

    protected async Task<Dictionary<string, string?>[]> Prices(int status = 2)
    {
       var response = await Client.GetAsync("/api/basics/prices");
       return await CheckResponseArray(response, status);
    }

    protected async Task<Dictionary<string, string?>[]> Realms(int status = 2)
    {
        var response = await Client.GetAsync("/api/plan/realms");
        return await CheckResponseArray(response, status);
    }

    protected async Task<Dictionary<string, string?>[]> VpnAccounts(string? target = null, int status = 2)
    {
        var url = "/api/vpn/accounts" + (target != null ? $"?target={target}" : "");
        var response = await Client.GetAsync(url);
        return await CheckResponseArray(response, status);
    }

    protected async Task<Dictionary<string, string?>> PlanState(int account_id, int status = 2)
    {
        var response = await Client.GetAsync($"/api/plan/plan-state?accountId={account_id}");
        return await CheckResponseObject(response, status);
    }

    protected async Task<Dictionary<string, string?>> PlanInfo(int account_id, int status = 2)
    {
        var response = await Client.GetAsync($"/api/plan/plan-info?accountId={account_id}");
        return await CheckResponseObject(response, status);
    }

    protected async Task<Dictionary<string, string?>> Estimate(int account_id, byte users, short? days, short? gigs, int status = 2)
    {
        var request = new RenewalRequest
        {
            AccountId = account_id,
            SimultaneousUserCount = users,
            Days = days,
            Gigabytes = gigs,
        };
        var response = await Client.PostAsJsonAsync("/api/plan/estimate", request);
        return await CheckResponseObject(response, status);
    }

    /// <summary>First-purchase estimate (no account): the realm is the picker's choice.</summary>
    protected async Task<Dictionary<string, string?>> EstimateFirstPurchase(int realm_id, byte users, short? days, short? gigs, int status = 2)
    {
        var request = new RenewalRequest
        {
            RealmId = realm_id,
            SimultaneousUserCount = users,
            Days = days,
            Gigabytes = gigs,
        };
        var response = await Client.PostAsJsonAsync("/api/plan/estimate", request);
        return await CheckResponseObject(response, status);
    }

    /// <summary>
    /// Renewal POST: the purchase target is the account itself — there is no
    /// user-level target on the request (Docs/29).
    /// </summary>
    protected async Task<Dictionary<string, string?>> Renewal(int account_id, byte users, short? days, short? gigs,
        int? realm_id = null, int status = 2)
    {
        var request = new RenewalRequest
        {
            AccountId = account_id,
            SimultaneousUserCount = users,
            Days = days,
            Gigabytes = gigs,
            RealmId = realm_id,
        };
        var response = await Client.PostAsJsonAsync("/api/plan/renewal", request);
        return await CheckResponseObject(response, status);
    }

    /// <summary>
    /// First purchase (Docs/22 D9): realm + optional username + plan. A
    /// <paramref name="target"/> buys on someone's behalf and goes through the
    /// user-level access check.
    /// </summary>
    protected async Task<Dictionary<string, string?>> NewAccount(string? username, int realm_id,
        byte users, short? days, short? gigs, string? target = null, int status = 2)
    {
        var request = new NewAccountRequest
        {
            Username = username,
            RealmId = realm_id,
            SimultaneousUserCount = users,
            Days = days,
            Gigabytes = gigs,
            Target = target,
        };
        var response = await Client.PostAsJsonAsync("/api/plan/new-account", request);
        return await CheckResponseObject(response, status);
    }

    /// <summary>Without <paramref name="target"/> the invoice opens in the acting user's own view.</summary>
    protected async Task<Dictionary<string, string?>> GetInvoice(int code, int status = 2, string? target = null)
    {
        var url = $"/api/billing/get-invoice?code={code}" + (target != null ? $"&target={target}" : "");

        var response = await Client.GetAsync(url);

        return await CheckResponseObject(response, status);
    }

    protected async Task<int?> Pay(int value, string? target = null, int status = 2)
    {
        var response = await Client.PostAsJsonAsync("/api/billing/pay", new { value, target });
        var result = await CheckResponse<int?>(response, status);
        return result?.Data;
    }

    protected async Task<ApiResult> RegisterReceipt(
        int code,
        int amount,
        byte[]? file = null,
        string? file_name = null,
        string? content_type = null,
        string? text = null,
        string? target = null,
        int status = 2)
    {
        using var form = new MultipartFormDataContent();

        form.Add(new StringContent(code.ToString()), "code");
        form.Add(new StringContent(amount.ToString()), "amount");

        if (target != null) form.Add(new StringContent(target), "target");
        if (text != null) form.Add(new StringContent(text), "text");

        if (file is { Length: > 0 })
        {
            var file_content = new ByteArrayContent(file);
            file_content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(
                content_type ?? "application/octet-stream");
            form.Add(file_content, "file", file_name ?? "receipt.jpg");
        }

        var response = await Client.PostAsync("/api/billing/register-receipt", form);
        return (await CheckResponse<object>(response, status))!;
    }

    /// <summary>Settles from the acting user's wallet, or from <paramref name="target"/>'s on their behalf.</summary>
    protected async Task SettleWallet(int code, int status = 2, string? target = null)
    {
        var response = await Client.PostAsJsonAsync("/api/billing/settle-wallet", new { code, target });

        await CheckResponse(response, status);
    }

    /// <summary>Records a bank receipt on the target payer (Docs/51 §1.3): evidence attached, credit counted at once.</summary>
    protected async Task AdminDeposit(string? target, int amount, string? text = null, int status = 2)
    {
        using var form = new MultipartFormDataContent();

        form.Add(new StringContent(amount.ToString()), "amount");
        if (target != null) form.Add(new StringContent(target), "target");
        if (text != null) form.Add(new StringContent(text), "text");

        var response = await Client.PostAsync("/api/billing/admin-deposit", form);
        await CheckResponse(response, status);
    }

    /// <summary>Records a gift on the target payer (Docs/51 §1.4).</summary>
    protected async Task Gift(string? target, int amount, int status = 2)
    {
        var response = await Client.PostAsJsonAsync("/api/billing/gift", new { target, amount });
        await CheckResponse(response, status);
    }

    protected async Task<Dictionary<string, string?>> WalletHistory(string? target = null, int page = 1, int status = 2)
    {
        var url = $"/api/wallet/history?page={page}" + (target != null ? $"&target={target}" : "");
        var response = await Client.GetAsync(url);
        return await CheckResponseObject(response, status);
    }

    /// <summary>Admin receipt queue (Docs/15 review phase): <c>status</c> is a BalanceStatus value or <c>all</c>; default = Verifying.</summary>
    protected async Task<Dictionary<string, string?>> Receipts(string? status = null, int page = 1, int status_code = 2)
    {
        var url = $"/api/billing/receipts?page={page}" + (status != null ? $"&status={status}" : "");
        var response = await Client.GetAsync(url);
        return await CheckResponseObject(response, status_code);
    }

    /// <summary>The stored receipt image — a raw file response, not an ApiResult envelope.</summary>
    protected async Task<HttpResponseMessage> ReceiptImage(int code)
    {
        return await Client.GetAsync($"/api/billing/receipt-image?code={code}");
    }

    protected async Task<ApiResult> ApproveReceipt(int code, int status_code = 2)
    {
        var response = await Client.PostAsJsonAsync("/api/billing/approve-receipt", new { code });
        return (await CheckResponse<object>(response, status_code))!;
    }

    protected async Task<ApiResult> RejectReceipt(int code, string reason = "مغایرت مبلغ با واریز بانکی", int status_code = 2)
    {
        var response = await Client.PostAsJsonAsync("/api/billing/reject-receipt", new { code, reason });
        return (await CheckResponse<object>(response, status_code))!;
    }

    protected async Task<ApiResult> RejectApproved(int code, string reason = "مغایرت مبلغ با واریز بانکی", int status_code = 2)
    {
        var response = await Client.PostAsJsonAsync("/api/billing/reject-approved", new { code, reason });
        return (await CheckResponse<object>(response, status_code))!;
    }

    protected async Task<Dictionary<string, string?>> UserList(string? search = null, int page = 1, int status = 2)
    {
        var url = $"/api/user/list?page={page}" +
                  (search != null ? $"&search={Uri.EscapeDataString(search)}" : "");
        var response = await Client.GetAsync(url);
        return await CheckResponseObject(response, status);
    }

    protected async Task UserCreate(string username, string password, int? type = null,
        string? owner = null, string? email = null, string? mobile = null,
        string firstname = "fname", string lastname = "lname", int status = 2)
    {
        var seed = Math.Abs(username.Aggregate(17, (current, c) => current * 31 + c));

        var response = await Client.PostAsJsonAsync("/api/user/create", new
        {
            username,
            password,
            firstname,
            lastname,
            email = email ?? $"{username}@gmail.com",
            mobile = mobile ?? $"+9893{seed % 100_000_000:D8}",
            type,
            owner,
        });
        await CheckResponse(response, status);
    }

    protected async Task UserSetPassword(string target, string password, int status = 2)
    {
        var response = await Client.PostAsJsonAsync("/api/user/set-password", new { target, password });
        await CheckResponse(response, status);
    }

    protected async Task UserSetType(string target, PanelUserType type, int status = 2)
    {
        var response = await Client.PostAsJsonAsync("/api/user/set-type", new { target, type });
        await CheckResponse(response, status);
    }

    protected async Task UserSetOwner(string target, string? owner, int status = 2)
    {
        var response = await Client.PostAsJsonAsync("/api/user/set-owner", new { target, owner });
        await CheckResponse(response, status);
    }

    /// <summary>Sets (or clears with null) the target's account prefix (Docs/42) — admin-only.</summary>
    protected async Task UserSetPrefix(string target, string? prefix, int status = 2)
    {
        var response = await Client.PostAsJsonAsync("/api/user/set-prefix", new { target, prefix });
        await CheckResponse(response, status);
    }

    protected async Task UserSetStatus(string target, PanelUserStatus status, int http_status = 2)
    {
        var response = await Client.PostAsJsonAsync("/api/user/set-status", new { target, status });
        await CheckResponse(response, http_status);
    }

    /// <summary>VPN-level status change (Docs/22 D12): 0=Active, 1=Suspended, 2=Deactivated.</summary>
    protected async Task UserSetAccountStatus(int account_id, VpnAccountStatus status, int http_status = 2)
    {
        var response = await Client.PostAsJsonAsync("/api/user/set-account-status", new { accountId = account_id, status });
        await CheckResponse(response, http_status);
    }

    protected async Task<Dictionary<string, string?>[]> ServerList(int status = 2)
    {
        var response = await Client.GetAsync("/api/server/list");
        return await CheckResponseArray(response, status);
    }

    protected async Task ServerCreate(object payload, int status = 2)
    {
        var response = await Client.PostAsJsonAsync("/api/server/create", payload);
        await CheckResponse(response, status);
    }

    protected async Task ServerUpdate(object payload, int status = 2)
    {
        var response = await Client.PostAsJsonAsync("/api/server/update", payload);
        await CheckResponse(response, status);
    }

    protected async Task ServerSetActive(int id, bool active, int status = 2)
    {
        var response = await Client.PostAsJsonAsync("/api/server/set-active", new { id, active });
        await CheckResponse(response, status);
    }

    protected static List<Dictionary<string, string?>> ParseItems(Dictionary<string, string?> page)
    {
        return JsonSerializer.Deserialize<JsonElement>(page["items"]!)
            .EnumerateArray()
            .Select(element => element.EnumerateObject()
                .ToDictionary(property => property.Name, property => property.Value.ToString()))
            .ToList();
    }

    /// <summary>
    /// Creates a panel user straight in the scenario database — register
    /// always creates an AccountCreator (Docs/40 D6), so
    /// dependent/manager fixtures must be seeded here.
    /// Docs/22 D9: no VPN credentials; the account arrives with the first purchase.
    /// </summary>
    protected async Task InsertAccount(string username, PanelUserType type,
        int? owner_id = null, PanelUserStatus status = PanelUserStatus.Active)
    {
        using var scope = ServiceProvider.CreateScope();

        var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();

        // deterministic per-username mobile (a length-based one collides)
        var seed = Math.Abs(username.Aggregate(17, (current, c) => current * 31 + c));

        int? group_id = null;
        if (type != PanelUserType.Admin)
        {
            var groups = scope.ServiceProvider.GetRequiredService<IUserGroupRepository>();
            group_id = (await groups.GetByCode(UserGroupEntity.WebsiteCode))?.Id
                ?? throw new InvalidOperationException("website group is missing from the scenario database");
        }

        await panel_user_repo.Save(new PanelUserEntity
        {
            Username = username,
            // Docs/42: the register/create default — every seeded user stays
            // new-account-capable at its ladder level
            AccountPrefix = username,
            Password = PasswordHasher.Hash("Passw0rd1"),
            Email = $"{username}@gmail.com",
            Mobile = $"+9891{seed % 100_000_000:D8}",
            Type = type,
            Owner = owner_id,
            Status = status,
            GroupId = group_id,
        });
    }

    protected async Task ChangeOVpn(int account_id, string token, string password,
        string? target = null, int status = 2)
    {
        var request = new ChangeOvpnRequest
        {
            AccountId = account_id,
            Target = target,
            Token = token,
            Password = password,
        };
        var response = await Client.PostAsJsonAsync("/api/vpn/change-ovpn", request);
        await CheckResponseObject(response, status);
    }

    protected async Task<HttpResponseMessage> DownloadConfig(int? account_id = null, int status = 2)
    {
        var url = "/api/vpn/download" + (account_id != null ? $"?accountId={account_id}" : "");
        var response = await Client.GetAsync(url);

        if (status != 2)
        {
            await CheckResponse(response, status);
            return response;
        }

        response.EnsureSuccessStatusCode();
        return response;
    }

    protected async Task FakeAddMoney(string username, int value)
    {
        using var scope = ServiceProvider.CreateScope();

        var panel_user_repo = scope.ServiceProvider.GetRequiredService<IPanelUserRepository>();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();

        var user = await panel_user_repo.GetUser(username);
        Assert.NotNull(user);

        await wallet_repo.Save(new WalletEntity
        {
            UserId = user.Id,
            Amount = value,
            Direction = BalanceDirection.Credit,
            Status = BalanceStatus.Completed,
            Description = "Fake Add Money",
        });
    }

    [GeneratedRegex(@"<div class=""code-box"">(\w+)</div>")]
    private static partial Regex CodeSelector();
}