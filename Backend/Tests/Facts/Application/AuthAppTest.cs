using FluentAssertions;
using Microsoft.Extensions.Options;
using PhotonBypass.Application.Authentication;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.ErrorHandler;
using PhotonBypass.ServerBridge.Services;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Test.Mock.MockOutSource;
using PhotonBypass.Test.Mock.MockServerBridge;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Facts.Application;

public class AuthAppTest : UnitLevelServiceInitializer
{
    [Fact]
    public async Task CheckUserPassword_InvalidAccount()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var result = await auth_app.CheckUserPassword("Invalid User", "some password");

        Assert.NotNull(result);
        Assert.Equal(401, result.Code);
    }

    [Fact]
    public async Task CheckUserPassword_InactiveAccount()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var result = await auth_app.CheckUserPassword("InactiveUser7", "some password");

        Assert.NotNull(result);
        Assert.Equal(401, result.Code);
    }

    [Fact]
    public async Task CheckUserPassword_InvalidPassword()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var result = await auth_app.CheckUserPassword("User99", "invalid password");

        Assert.NotNull(result);
        Assert.Equal(401, result.Code);
    }

    [Fact]
    public async Task CheckUserPassword_WithTargetArea()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var result = await auth_app.CheckUserPassword("User99", "abc");

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
        Assert.NotNull(result.Data);
        Assert.Equal("User99", result.Data.Username);
        Assert.NotNull(result.Data.TargetArea);
        // DependentUser11 is the remaining subordinate of User99 (User2/User3
        // are ownerless customers in the mock data, Docs/40)
        Assert.Single(result.Data.TargetArea);
        // Docs/44: each targetArea entry carries the namespace root too — the
        // on-behalf first-purchase form renders it as its prepend
        Assert.Equal("DependentUser11", result.Data.TargetArea["DependentUser11"].AccountPrefix);
        // the mock row is an ownerless non-manager — Customer (Docs/40 D6)
        Assert.Equal(PanelUserType.Customer, result.Data.Type);
        Assert.True(result.Data.CanRenew);
        Assert.False(result.Data.CanCreateAccount);
        // Docs/42: the login answer carries the namespace root (the
        // fixture's default = the panel username)
        Assert.Equal("User99", result.Data.AccountPrefix);

        // Docs/22 §3.5: the login answer carries the account list for the switcher
        var account = Assert.Single(result.Data.Accounts);
        Assert.Equal("User99", account.Username);
        Assert.Equal((int)VpnAccountStatus.Active, account.Status);

        // Docs/24 D6: the switcher renders the customer-facing title, the Name stays on the wire
        Assert.Equal("Realm-LO-1", account.RealmName);
        Assert.Equal("سرور تست ۱", account.RealmTitle);
    }

    [Fact]
    public async Task CheckUserPassword_LoginCarriesDeactivatedAccountsWithTheExhaustedFlag()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var vpn_account_moq = scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>();

        // Docs/31 D1/D2: the abandonment lifecycle deactivated this account
        // after its plan ran out — the login answer keeps it listed (the
        // revival renewal target) with the «اتمام پلن» flag
        vpn_account_moq.Data.First(account => account.Username == "User4").Status = VpnAccountStatus.Deactivated;

        var result = await auth_app.CheckUserPassword("User4", "abc");

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);

        var account = Assert.Single(result.Data!.Accounts);
        Assert.Equal("User4", account.Username);
        Assert.Equal((int)VpnAccountStatus.Deactivated, account.Status);
        Assert.True(account.PlanExhausted);
    }

    [Fact]
    public async Task CheckUserPassword_WithoutTargetArea()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var result = await auth_app.CheckUserPassword("User4", "abc");

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
        Assert.NotNull(result.Data);
        Assert.Equal("User4", result.Data.Username);
        Assert.NotNull(result.Data.TargetArea);
        Assert.Empty(result.Data.TargetArea);
    }

    /// <summary>
    /// Docs/42 decision 7: the ladder alone does not make a login capable of
    /// new accounts — the derived canCreateAccount needs the namespace root
    /// too, so an admin-cleared prefix closes the buy-new-account mode.
    /// </summary>
    [Fact]
    public async Task CheckUserPassword_CanCreateAccountNeedsAPrefix()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var account_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();

        account_moq.Data["User99"].Type = PanelUserType.AccountCreator;
        account_moq.Data["User99"].AccountPrefix = null;

        var frozen = await auth_app.CheckUserPassword("User99", "abc");

        Assert.False(frozen.Data!.CanCreateAccount);
        Assert.Null(frozen.Data.AccountPrefix);

        account_moq.Data["User99"].AccountPrefix = "User99";

        var capable = await auth_app.CheckUserPassword("User99", "abc");

        Assert.True(capable.Data!.CanCreateAccount);
        Assert.Equal("User99", capable.Data.AccountPrefix);
    }

    [Fact]
    public async Task CheckUserPassword_InvalidPassword_SendsTheSocialAlertWithTheAccount()
    {
        using var scope = App.Services.CreateScope();
        var social_moq = scope.ServiceProvider.GetRequiredService<SocialMediaServiceMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        PanelUserEntity? alerted_account = null;
        social_moq.OnInvalidPasswordAlert += account => alerted_account = account;

        var result = await auth_app.CheckUserPassword("User99", "invalid password");

        Assert.Equal(401, result.Code);
        alerted_account.Should().NotBeNull();
        alerted_account!.Username.Should().Be("User99");
    }

    [Fact]
    public async Task CheckUserPassword_SocialAlertFailure_DoesNotBreakTheLoginAnswer()
    {
        using var scope = App.Services.CreateScope();
        var social_moq = scope.ServiceProvider.GetRequiredService<SocialMediaServiceMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        social_moq.OnInvalidPasswordAlert += _ => throw new InvalidOperationException("bot unreachable");

        var result = await auth_app.CheckUserPassword("User99", "invalid password");

        // best-effort alert: the 401 goes out even when the channel is down
        Assert.Equal(401, result.Code);
    }

    [Fact]
    public async Task CheckUserPassword_RejectionsCarryOneNeutralMessage()
    {
        using var scope = App.Services.CreateScope();
        var account_repo_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        account_repo_moq.Data["User99"].Status = PanelUserStatus.Deactivated;

        var rejections = new[]
        {
            await auth_app.CheckUserPassword("Invalid User", "some password"),
            await auth_app.CheckUserPassword("User4", "invalid password"),
            await auth_app.CheckUserPassword("User99", "abc"),
        };

        Assert.All(rejections, result =>
        {
            Assert.Equal(401, result.Code);
            Assert.Null(result.Data);
            Assert.False(string.IsNullOrWhiteSpace(result.Message));
        });

        rejections.Select(result => result.Message).Should().AllBeEquivalentTo(rejections[0].Message);
    }

    [Fact]
    public async Task ForgetPassword_NeitherEmailNorMobile_IsTreatedAsUsername_NeutralAnswer()
    {
        using var scope = App.Services.CreateScope();
        var email_handler_moq = scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        var send_count = 0;
        email_handler_moq.OnSend += _ => send_count++;

        // no pattern check rejects it anymore (D4): every non-email/mobile
        // input is a username lookup with the same neutral answer
        var result = await auth_app.ForgetPassword("invalid email/mobile");

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
        Assert.Equal(0, send_count);
    }

    [Fact]
    public async Task ForgetPassword_UsernameWithSocialChat_SendsTheCodeToTheChat()
    {
        using var scope = App.Services.CreateScope();
        var email_handler_moq = scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>();
        var social_moq = scope.ServiceProvider.GetRequiredService<SocialMediaServiceMoq>();
        var account_repo_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var reset_moq = scope.ServiceProvider.GetRequiredService<ResetPassRepositoryMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        account_repo_moq.Data["User4"].IsEmailValid = true;
        account_repo_moq.Data["User4"].TelegramChatId = 777;
        social_moq.SupportsAccounts = true;

        (PanelUserEntity? account, string code)? social_send = null;
        social_moq.OnSendResetPasswordLink += (account, code) => social_send = (account, code);

        var email_send_count = 0;
        email_handler_moq.OnSend += _ => email_send_count++;

        var result = await auth_app.ForgetPassword("User4");

        Assert.Equal(2, result.Code / 100);

        // telegram-first (D5): the connected chat wins, the email is untouched
        social_send.Should().NotBeNull();
        social_send!.Value.account.Username.Should().Be("User4");
        social_send.Value.code.Should().NotBeNullOrEmpty();

        email_send_count.Should().Be(0);

        // the code is stored and still valid: the user may retry the entry
        var stored = await reset_moq.Object.GetAccount(social_send.Value.code);

        stored.Should().NotBeNull();
        stored!.UserId.Should().Be(account_repo_moq.Data["User4"].Id);
        stored.ExpireDate.Should().BeAfter(DateTime.Now);
    }

    [Fact]
    public async Task ForgetPassword_UsernameWithoutSocialChat_FallsBackToEmail()
    {
        using var scope = App.Services.CreateScope();
        var email_handler_moq = scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>();
        var social_moq = scope.ServiceProvider.GetRequiredService<SocialMediaServiceMoq>();
        var account_repo_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        // no social reach, but a validated email (D6)
        account_repo_moq.Data["User4"].IsEmailValid = true;
        social_moq.SupportsAccounts = false;

        var social_send_count = 0;
        social_moq.OnSendResetPasswordLink += (_, _) => social_send_count++;

        EmailMessage? sent = null;
        email_handler_moq.OnSend += mail => sent = mail;

        var result = await auth_app.ForgetPassword("User4");

        Assert.Equal(2, result.Code / 100);

        social_send_count.Should().Be(0);
        sent.Should().NotBeNull();
        sent!.ToAddress.Should().Be("user4@gmail.com");
    }

    [Fact]
    public async Task ForgetPassword_UsernameWithoutAnyChannel_StaysNeutral()
    {
        using var scope = App.Services.CreateScope();
        var email_handler_moq = scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>();
        var social_moq = scope.ServiceProvider.GetRequiredService<SocialMediaServiceMoq>();
        var account_repo_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var reset_moq = scope.ServiceProvider.GetRequiredService<ResetPassRepositoryMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        account_repo_moq.Data["User4"].IsEmailValid = false;
        social_moq.SupportsAccounts = false;

        var email_send_count = 0;
        var social_send_count = 0;
        var stored_code_count = 0;

        email_handler_moq.OnSend += _ => email_send_count++;
        social_moq.OnSendResetPasswordLink += (_, _) => social_send_count++;
        reset_moq.OnAddHashCode += _ => stored_code_count++;

        var result = await auth_app.ForgetPassword("User4");

        // neutral — and indistinguishable from the unknown-account answer
        Assert.Equal(2, result.Code / 100);
        Assert.Equal("اگر این حساب ثبت شده باشد، پیام بازیابی ارسال شد.", result.Message);

        email_send_count.Should().Be(0);
        social_send_count.Should().Be(0);
        stored_code_count.Should().Be(0);
    }

    [Fact]
    public async Task ForgetPassword_Username_SocialSendFailure_ThrowsButKeepsTheCode()
    {
        using var scope = App.Services.CreateScope();
        var social_moq = scope.ServiceProvider.GetRequiredService<SocialMediaServiceMoq>();
        var account_repo_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var reset_moq = scope.ServiceProvider.GetRequiredService<ResetPassRepositoryMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        social_moq.SupportsAccounts = true;
        account_repo_moq.Data["User4"].TelegramChatId = 777;

        var code = string.Empty;
        reset_moq.OnAddHashCode += entity => code = entity.HashCode;

        social_moq.OnSendResetPasswordLink += (_, _) => throw new InvalidOperationException("bot unreachable");

        var function = () => auth_app.ForgetPassword("User4");

        (await function.Should().ThrowAsync<UserException>())
            .Which.UserMessage.Should().Contain("ارسال پیام ناموفق بود");

        var stored = await reset_moq.Object.GetAccount(code);

        stored.Should().NotBeNull("the stored code must survive a failed send");
        stored!.ExpireDate.Should().BeAfter(DateTime.Now);
    }

    [Fact]
    public async Task ForgetPassword_Username_SocialSendFailureWithValidEmail_FallsBackToEmailWithTheSameCode()
    {
        using var scope = App.Services.CreateScope();
        var email_handler_moq = scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>();
        var social_moq = scope.ServiceProvider.GetRequiredService<SocialMediaServiceMoq>();
        var account_repo_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var reset_moq = scope.ServiceProvider.GetRequiredService<ResetPassRepositoryMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        account_repo_moq.Data["User4"].IsEmailValid = true;
        account_repo_moq.Data["User4"].TelegramChatId = 777;
        social_moq.SupportsAccounts = true;

        social_moq.OnSendResetPasswordLink += (_, _) => throw new InvalidOperationException("bot unreachable");

        var stored_code_count = 0;
        var stored_code = string.Empty;
        reset_moq.OnAddHashCode += entity =>
        {
            stored_code_count++;
            stored_code = entity.HashCode;
        };

        EmailMessage? fallback_mail = null;
        email_handler_moq.OnSend += mail => fallback_mail = mail;

        var result = await auth_app.ForgetPassword("User4");

        // neutral success: the fallback channel delivered the code
        Assert.Equal(2, result.Code / 100);
        Assert.Equal("اگر این حساب ثبت شده باشد، پیام بازیابی ارسال شد.", result.Message);

        // a second StoreResetCode would retire the first code — the fallback
        // must re-announce the SAME stored code instead
        stored_code_count.Should().Be(1);

        fallback_mail.Should().NotBeNull();
        fallback_mail!.ToAddress.Should().Be("user4@gmail.com");
        fallback_mail.PlainTextBody.Should().Contain(stored_code);
    }

    [Fact]
    public async Task ForgetPassword_Username_SocialAndEmailBothFail_ThrowsEmailFailureButKeepsTheCode()
    {
        using var scope = App.Services.CreateScope();
        var email_handler_moq = scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>();
        var social_moq = scope.ServiceProvider.GetRequiredService<SocialMediaServiceMoq>();
        var account_repo_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var reset_moq = scope.ServiceProvider.GetRequiredService<ResetPassRepositoryMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        account_repo_moq.Data["User4"].IsEmailValid = true;
        account_repo_moq.Data["User4"].TelegramChatId = 777;
        social_moq.SupportsAccounts = true;

        social_moq.OnSendResetPasswordLink += (_, _) => throw new InvalidOperationException("bot unreachable");
        email_handler_moq.OnSend += _ => throw new InvalidOperationException("smtp unavailable");

        var code = string.Empty;
        reset_moq.OnAddHashCode += entity => code = entity.HashCode;

        var function = () => auth_app.ForgetPassword("User4");

        (await function.Should().ThrowAsync<UserException>())
            .Which.UserMessage.Should().Contain("ارسال ایمیل ناموفق بود");

        var stored = await reset_moq.Object.GetAccount(code);

        stored.Should().NotBeNull("the stored code must survive both failed channels");
        stored!.ExpireDate.Should().BeAfter(DateTime.Now);
    }

    [Fact]
    public async Task ForgetPassword_UsernameLimiter_ConsumesSlotsLikeEveryInput()
    {
        using var scope = App.Services.CreateScope();
        var social_moq = scope.ServiceProvider.GetRequiredService<SocialMediaServiceMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        social_moq.SupportsAccounts = true;

        var send_count = 0;
        social_moq.OnSendResetPasswordLink += (_, _) => send_count++;

        // an unknown username burns its own three slots
        for (var request = 0; request < 3; request++)
        {
            var result = await auth_app.ForgetPassword("GhostUser");

            Assert.Equal(2, result.Code / 100);
        }

        send_count.Should().Be(0);

        // the real account appears, but its identifier's window is spent
        var fourth = await auth_app.ForgetPassword("User4");

        fourth.Code.Should().Be(200);
        send_count.Should().Be(0);
    }

    [Fact]
    public async Task ForgetPassword_InvalidAccount_ViaEmail()
    {
        using var scope = App.Services.CreateScope();
        var email_handler_moq = scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        var is_sent = false;
        email_handler_moq.OnSend += _ => is_sent = true;

        var result = await auth_app.ForgetPassword("ali_moli@diff.com");

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
        Assert.False(is_sent);
    }

    [Fact]
    public async Task ForgetPassword_InactiveAccount_ViaEmail()
    {
        using var scope = App.Services.CreateScope();
        var email_handler_moq = scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        var is_sent = false;
        email_handler_moq.OnSend += _ => is_sent = true;

        var result = await auth_app.ForgetPassword("user7@gmail.com");

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
        Assert.False(is_sent);
    }

    [Fact]
    public async Task ForgetPassword_SendEmail()
    {
        using var scope = App.Services.CreateScope();
        var email_handler_moq = scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        email_handler_moq.OnSend += message =>
        {
            Assert.NotNull(message);
            Assert.Equal("user4@gmail.com", message.ToAddress);
        };

        var result = await auth_app.ForgetPassword("user4@gmail.com");

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
    }

    [Fact]
    public async Task ForgetPassword_FourthRequestWithinTheHour_ReturnsNeutralMessageWithoutSending()
    {
        using var scope = App.Services.CreateScope();
        var email_handler_moq = scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        var send_count = 0;
        email_handler_moq.OnSend += _ => send_count++;

        for (var request = 1; request <= 3; request++)
        {
            var result = await auth_app.ForgetPassword("user4@gmail.com");

            Assert.Equal(2, result.Code / 100);
        }

        Assert.Equal(3, send_count);

        var fourth = await auth_app.ForgetPassword("user4@gmail.com");

        // the limit is invisible to the caller: same neutral 2xx answer
        Assert.NotNull(fourth);
        Assert.Equal(2, fourth.Code / 100);
        Assert.Equal(3, send_count);
    }

    [Fact]
    public async Task ForgetPassword_RateLimit_WorksPerEmailAddress()
    {
        using var scope = App.Services.CreateScope();
        var email_handler_moq = scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        var send_count = 0;
        email_handler_moq.OnSend += _ => send_count++;

        for (var request = 0; request < 3; request++)
        {
            await auth_app.ForgetPassword("user4@gmail.com");
        }

        // another address has its own window: this one still goes through
        var other = await auth_app.ForgetPassword("user5@gmail.com");

        Assert.Equal(2, other.Code / 100);
        Assert.Equal(4, send_count);
    }

    [Fact]
    public async Task ForgetPassword_UnknownAccount_ConsumesRateLimitSlots()
    {
        using var scope = App.Services.CreateScope();
        var email_handler_moq = scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var account_repo_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();

        var send_count = 0;
        email_handler_moq.OnSend += _ => send_count++;

        // three requests for an address that has no account: each consumes a
        // slot BEFORE the lookup, so the limiter cannot be used to tell
        // whether the account exists
        for (var request = 0; request < 3; request++)
        {
            var result = await auth_app.ForgetPassword("rate.user@gmail.com");

            Assert.Equal(2, result.Code / 100);
        }

        send_count.Should().Be(0);

        // the account appears (registered meanwhile) but its window is spent
        account_repo_moq.Data["RateUser"] = new PanelUserEntity
        {
            Id = 3000,
            Username = "RateUser",
            Email = "rate.user@gmail.com",
            Status = PanelUserStatus.Active,
        };

        var fourth = await auth_app.ForgetPassword("rate.user@gmail.com");

        fourth.Code.Should().Be(200);
        send_count.Should().Be(0);
    }

    [Fact]
    public async Task ForgetPassword_NewRequest_ExpiresThePreviousCodes()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var reset_moq = scope.ServiceProvider.GetRequiredService<ResetPassRepositoryMoq>();

        var codes = new List<string>();
        var expired_accounts = new List<int>();
        reset_moq.OnAddHashCode += entity => codes.Add(entity.HashCode);
        reset_moq.OnExpireActiveCodes += expired_accounts.Add;

        await auth_app.ForgetPassword("user4@gmail.com");
        await auth_app.ForgetPassword("user4@gmail.com");

        codes.Should().HaveCount(2);
        expired_accounts.Should().AllBeEquivalentTo(4);

        // the first code exists but is expired: only the newest one works
        var first_code = await reset_moq.Object.GetAccount(codes[0]);

        first_code.Should().NotBeNull();
        first_code!.ExpireDate.Should().BeOnOrBefore(DateTime.Now);
    }

    [Fact]
    public async Task ForgetPassword_EmailFailure_ThrowsUserExceptionButKeepsTheCode()
    {
        using var scope = App.Services.CreateScope();
        var email_handler_moq = scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var reset_moq = scope.ServiceProvider.GetRequiredService<ResetPassRepositoryMoq>();

        var code = string.Empty;
        reset_moq.OnAddHashCode += entity => code = entity.HashCode;

        email_handler_moq.OnSend += _ => throw new InvalidOperationException("smtp unavailable");

        var function = () => auth_app.ForgetPassword("user4@gmail.com");

        (await function.Should().ThrowAsync<UserException>())
            .Which.UserMessage.Should().Contain("ارسال ایمیل ناموفق بود");

        code.Should().NotBeNullOrEmpty("the stored code must survive a failed send");

        var stored = await reset_moq.Object.GetAccount(code);

        stored.Should().NotBeNull();
        stored!.ExpireDate.Should().BeAfter(DateTime.Now);
    }

    [Fact]
    public async Task Register_EmptyUsername()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var function = () => auth_app.Register(new RegisterModel
        {
            Email = "test.email.com",
            Mobile = "09123456789",
        });

        await function.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task Register_UsernamePattern()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var function = () => auth_app.Register(new RegisterModel
        {
            Username = "invalid username",
            Email = "test.email.com",
            Mobile = "09123456789",
        });

        await function.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task Register_EmptyMobileAndEmail()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var function = () => auth_app.Register(new RegisterModel
        {
            Username = "username10",
            Email = null,
            Mobile = null,
        });

        await function.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task Register_EmailPattern()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var function = () => auth_app.Register(new RegisterModel
        {
            Username = "username10",
            Email = "invalid email address",
            Mobile = null,
        });

        await function.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task Register_MobileNumberPattern()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var function = () => auth_app.Register(new RegisterModel
        {
            Username = "username10",
            Email = null,
            Mobile = "invalid mobile number",
        });

        await function.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task Register_DuplicatedUsername()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var function = () => auth_app.Register(new RegisterModel
        {
            Username = "User99",
            Email = null,
            Mobile = "09123456789",
        });

        await function.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task Register_DuplicatedEmail()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var function = () => auth_app.Register(new RegisterModel
        {
            Username = "username10",
            Email = "user1@gmail.com",
            Mobile = null,
        });

        await function.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task Register_DuplicatedMobile()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var function = () => auth_app.Register(new RegisterModel
        {
            Username = "username10",
            Email = null,
            Mobile = "09113456789",
        });

        await function.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task Register_Success()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var account_mock = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();

        account_mock.OnSave += (account) => Assert.Equal("+989113456799", account.Mobile);

        var result = await auth_app.Register(new RegisterModel
        {
            Username = "username10",
            Email = null,
            Mobile = "09113456799",
            Password = "Passw0rd1",
        });

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
    }

    [Fact]
    public async Task Register_Success_CreatesAnAccountCreator()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var account_mock = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();

        // Docs/40 D6: the first purchase of a website user is a new account,
        // so registration lands on AccountCreator — not plain Customer.
        // Docs/42 D3: the default account prefix is the panel username, so
        // the website purchase funnel stays exactly as it was.
        account_mock.OnSave += account =>
        {
            Assert.Equal(PanelUserType.AccountCreator, account.Type);
            Assert.Equal("username10", account.AccountPrefix);
        };

        var result = await auth_app.Register(new RegisterModel
        {
            Username = "username10",
            Email = null,
            Mobile = "09113456799",
            Password = "Passw0rd1",
        });

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
    }

    [Fact]
    public async Task Register_DisabledByConfig_RejectedWith403()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var options = scope.ServiceProvider.GetRequiredService<IOptions<ManagementOptions>>();

        options.Value.AllowRegistration = false;

        var function = () => auth_app.Register(new RegisterModel
        {
            Username = "username10",
            Email = null,
            Mobile = "09113456799",
        });

        (await function.Should().ThrowAsync<UserException>())
            .Which.HttpCode.Should().Be(403);
    }

    [Fact]
    public async Task Register_WithEmail_SendsWelcomeEmail()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var email_handler_moq = scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>();

        EmailMessage? sent = null;
        email_handler_moq.OnSend += mail => sent = mail;

        var result = await auth_app.Register(new RegisterModel
        {
            Username = "username10",
            Email = "welcome.user@gmail.com",
            Mobile = "09113456799",
            Password = "Passw0rd1",
        });

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);

        sent.Should().NotBeNull("a registration with an email must send the welcome mail");
        sent!.ToAddress.Should().Be("welcome.user@gmail.com");
        sent.Subject.Should().Contain("خوش آمدید");
        sent.HtmlBody.Should().Contain("username10");
        sent.PlainTextBody.Should().Contain("username10");
    }

    [Fact]
    public async Task Register_WithoutEmail_SendsNoWelcomeEmail()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var email_handler_moq = scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>();

        var send_count = 0;
        email_handler_moq.OnSend += _ => send_count++;

        var result = await auth_app.Register(new RegisterModel
        {
            Username = "username10",
            Email = null,
            Mobile = "09113456799",
            Password = "Passw0rd1",
        });

        Assert.Equal(2, result.Code / 100);
        send_count.Should().Be(0);
    }

    [Fact]
    public async Task Register_WelcomeEmailFailure_DoesNotFailTheRegistration()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var email_handler_moq = scope.ServiceProvider.GetRequiredService<EmailHandlerMoq>();

        email_handler_moq.OnSend += _ => throw new InvalidOperationException("smtp unavailable");

        var result = await auth_app.Register(new RegisterModel
        {
            Username = "username10",
            Email = "welcome.user@gmail.com",
            Mobile = "09113456799",
            Password = "Passw0rd1",
        });

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
    }

    [Fact]
    public async Task Register_SocialAlertFailure_DoesNotFailTheRegistration()
    {
        using var scope = App.Services.CreateScope();
        var social_moq = scope.ServiceProvider.GetRequiredService<SocialMediaServiceMoq>();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        social_moq.OnNewUserRegistrationAlert += _ => throw new InvalidOperationException("bot unreachable");

        var result = await auth_app.Register(new RegisterModel
        {
            Username = "username10",
            Email = null,
            Mobile = "09113456799",
            Password = "Passw0rd1",
        });

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
    }

    [Fact]
    public async Task ResetPassword_UnknownCode_Throws()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();

        var function = () => auth_app.ResetPassword("unknown-code", "NewPassword1");

        await function.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task ResetPassword_ExpiredCode_Throws()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var reset_repo = scope.ServiceProvider.GetRequiredService<IResetPassRepository>();

        await reset_repo.AddHashCode(new ResetPassEntity
        {
            UserId = 1,
            HashCode = "expired-code",
            ExpireDate = DateTime.Now.AddDays(-1),
        });

        var function = () => auth_app.ResetPassword("expired-code", "NewPassword1");

        await function.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task ResetPassword_ValidCode_ChangesPassword()
    {
        using var scope = App.Services.CreateScope();
        var auth_app = scope.ServiceProvider.GetRequiredService<IAuthApplication>();
        var account_repo_moq = scope.ServiceProvider.GetRequiredService<PanelUserRepositoryMoq>();
        var reset_repo = scope.ServiceProvider.GetRequiredService<IResetPassRepository>();

        var account_id = account_repo_moq.Data["User99"].Id;

        await reset_repo.AddHashCode(new ResetPassEntity
        {
            UserId = account_id,
            HashCode = "valid-code",
            ExpireDate = DateTime.Now.AddMinutes(10),
        });

        var result = await auth_app.ResetPassword("valid-code", "NewPassword1");

        Assert.NotNull(result);
        Assert.Equal(2, result.Code / 100);
        PasswordHasher.Verify("NewPassword1", account_repo_moq.Data["User99"].Password)
            .Should().BeTrue();
    }
}
