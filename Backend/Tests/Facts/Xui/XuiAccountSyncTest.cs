using FluentAssertions;
using Moq;
using PhotonBypass.Domain.Account.Business;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan.Business;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Infra.Radius;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Test.Mock.MockXuiPanel;
using PhotonBypass.Xui.WebService;

namespace PhotonBypass.Test.Facts.Xui;

public class XuiAccountSyncTest : UnitLevelServiceInitializer
{
    private static readonly ServerEntity Server = new()
    {
        Id = 50,
        IsActive = true,
        RealmId = 1,
        Name = "XuiServer",
        IpAddress = "10.0.0.50",
        DomainName = "xui.photon-bypass.com",
        Features = ServerFeature.Xui | ServerFeature.V2ray,
    };

    [Fact]
    public async Task SyncUserAndActive_ExistingClient_PushesCounterPlusRemainingWithoutReset()
    {
        using var scope = App.Services.CreateScope();

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();

        var account = new VpnAccountEntity
        {
            Id = 3,
            RealmId = Server.RealmId,
            Username = "User3",
            VpnPassword = "4c1f3b2a-1111-2222-3333-444455556666",
        };

        var renewal = new RenewalEntity
        {
            Id = 11,
            VpnAccountId = 3,
            SimultaneousUser = 2,
            TrafficLimit = 25 * StaticValues.BytesInGigLong,
            TimeLimitInDays = 30,
            LastSeenCounter = 5000,
            LastPollTime = DateTime.Now.AddHours(-1),
            TrafficUsed = 5000,
        };

        api_moq.AddClient("User3", "old-uuid", 400, 600);

        // Docs/50 phase 6: the account's anchor lives on its data-plane binding — the
        // push resets the x-ui counter, so it re-bases the binding too
        var binding_moq = scope.ServiceProvider.GetRequiredService<DataPlaneBindingRepositoryMoq>();
        binding_moq.Data.Add(new DataPlaneBindingEntity
        {
            AccountId = 3,
            ServerId = 99,
            CounterAnchor = 5000,
            LastPollAt = DateTime.Now.AddHours(-1),
        });

        var service = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.Xui);

        await service.SyncUserAndActive(Server, account, renewal);

        api_moq.Calls.Should().Equal("update:User3");

        var pushed = api_moq.Clients.Single();
        pushed.Email.Should().Be("User3");
        pushed.Uuid.Should().Be(account.VpnPassword);
        pushed.Enable.Should().BeTrue();
        // Docs/50 D7 as amended (2026-12-26): total = live counter (400 + 600) + the legacy
        // head's remaining (its own share minus TrafficUsed 5000); no reset
        pushed.TotalTrafficBytes.Should().Be(1000 + renewal.TrafficLimit!.Value - 5000);
        pushed.LimitIp.Should().Be(2);
        pushed.ExpiryTime.Should().BeGreaterThan(0);
        pushed.Reset.Should().Be(0);

        // the adapter touches neither the renewal nor its legacy anchor columns —
        // the columns are read-only, consulted by DataPlaneAnchor.Of alone ...
        renewal.LastSeenCounter.Should().Be(5000);
        renewal.LastPollTime.Should().NotBeNull();

        renewal_moq.Verify(repository => repository.Save(It.IsAny<RenewalEntity>()), Times.Never);

        // ... and the push never touches an anchored binding: the counter was not reset
        var binding = binding_moq.Data.Should().ContainSingle(b => b.AccountId == 3).Which;
        binding.CounterAnchor.Should().Be(5000);
        binding.ServerId.Should().Be(99);
    }

    /// <summary>
    /// Docs/50 phase 6: an account that was never polled or pushed has no binding — the
    /// first push creates it, already re-based.
    /// </summary>
    [Fact]
    public async Task SyncUserAndActive_ExistingClientWithoutABinding_AnchorsItToTheLiveCounter()
    {
        using var scope = App.Services.CreateScope();

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        var binding_moq = scope.ServiceProvider.GetRequiredService<DataPlaneBindingRepositoryMoq>();

        var account = new VpnAccountEntity
        {
            Id = 3,
            RealmId = Server.RealmId,
            Username = "User3",
            VpnPassword = "4c1f3b2a-1111-2222-3333-444455556666",
        };

        var renewal = new RenewalEntity
        {
            Id = 11,
            VpnAccountId = 3,
            SimultaneousUser = 2,
            TrafficLimit = 25 * StaticValues.BytesInGigLong,
            TimeLimitInDays = 30,
        };

        api_moq.AddClient("User3", "old-uuid", 400, 600);

        var service = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.Xui);

        binding_moq.Data.Should().BeEmpty();

        await service.SyncUserAndActive(Server, account, renewal);

        // the counter was not reset, so the first poll must not charge the lifetime counter
        var binding = binding_moq.Data.Should().ContainSingle(b => b.AccountId == 3).Which;
        binding.CounterAnchor.Should().Be(1000);
        binding.ServerId.Should().Be(Server.Id);
    }

    [Fact]
    public async Task SyncUserAndActive_UnknownClient_AddsInsteadOfUpdating()
    {
        using var scope = App.Services.CreateScope();

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();

        var account = new VpnAccountEntity
        {
            Id = 3,
            RealmId = Server.RealmId,
            Username = "User3",
            VpnPassword = null!,
        };

        var renewal = new RenewalEntity
        {
            Id = 11,
            VpnAccountId = 3,
            SimultaneousUser = 1,
            TrafficLimit = 25 * StaticValues.BytesInGigLong,
            TimeLimitInDays = null,
        };

        var service = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.Xui);

        await service.SyncUserAndActive(Server, account, renewal);

        api_moq.Calls.Should().Equal("add:User3");

        var added = api_moq.Clients.Single();
        added.Uuid.Should().NotBeNullOrEmpty();
        added.ExpiryTime.Should().Be(0, "a traffic-only renewal must encode 'never' as 0");
        added.TotalTrafficBytes.Should().Be(renewal.TrafficLimit);
    }

    [Fact]
    public async Task SyncUserAndActive_LegacyStackedHead_PushesCounterPlusStackedRemainingAndStoredExpiry()
    {
        using var scope = App.Services.CreateScope();

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();

        var account = new VpnAccountEntity
        {
            Id = 3,
            RealmId = Server.RealmId,
            Username = "User3",
            VpnPassword = "4c1f3b2a-1111-2222-3333-444455556666",
        };

        // D16: 20G remaining + this renewal's 25G share, expiry frozen at purchase
        var stacked_expiry = DateTime.Now.AddDays(96);

        var renewal = new RenewalEntity
        {
            Id = 12,
            VpnAccountId = 3,
            SimultaneousUser = 2,
            TrafficLimit = 25 * StaticValues.BytesInGigLong,
            TimeLimitInDays = 30,
            CumulativeTrafficLeft = 45 * StaticValues.BytesInGigLong,
            ExpirationDate = stacked_expiry,
            LastSeenCounter = 5000,
            LastPollTime = DateTime.Now.AddHours(-1),
            TrafficUsed = 5000,
        };

        var service = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.Xui);

        await service.SyncUserAndActive(Server, account, renewal);

        var pushed = api_moq.Clients.Single();
        // no live client in this test: counter 0 + stacked 45G minus TrafficUsed 5000
        pushed.TotalTrafficBytes.Should().Be(45 * StaticValues.BytesInGigLong - 5000);
        pushed.ExpiryTime.Should().Be(new DateTimeOffset(stacked_expiry).ToUnixTimeMilliseconds());
        pushed.LimitIp.Should().Be(2);
    }

    [Fact]
    public async Task SyncUserAndActive_UnlimitedStack_PushesZeroTotalAndNeverExpiry()
    {
        using var scope = App.Services.CreateScope();

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();

        var account = new VpnAccountEntity
        {
            Id = 3,
            RealmId = Server.RealmId,
            Username = "User3",
            VpnPassword = null!,
        };

        // previous plan was unlimited → the stacked quota is unlimited (0),
        // no time limit → expiry 0
        var renewal = new RenewalEntity
        {
            Id = 13,
            VpnAccountId = 3,
            SimultaneousUser = 1,
            TrafficLimit = null,
            TimeLimitInDays = null,
            CumulativeTrafficLeft = null,
            ExpirationDate = null,
        };

        var service = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.Xui);

        await service.SyncUserAndActive(Server, account, renewal);

        var pushed = api_moq.Clients.Single();
        pushed.TotalTrafficBytes.Should().Be(0);
        pushed.ExpiryTime.Should().Be(0);
    }

    [Fact]
    public async Task SyncUserAndActive_ExistingClient_EchoesTheLiveSubscriptionFields()
    {
        // Docs/46 D5: x-ui replaces the stored client with the payload's raw
        // object — the update must echo the live subId/tgId/flow or they are
        // wiped (the sweep's disable already wiped 26+27 live clients)
        using var scope = App.Services.CreateScope();

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();

        api_moq.AddClient("User3", "old-live-uuid", 400, 600);

        var seeded = api_moq.Clients.Single();
        seeded.SubId = "8vqm1yozda71rnho";
        seeded.TgId = "12345";
        seeded.Flow = "xtls-rprx-vision";

        var account = new VpnAccountEntity
        {
            Id = 3,
            RealmId = Server.RealmId,
            Username = "User3",
            VpnPassword = "4c1f3b2a-1111-2222-3333-444455556666",
        };

        var renewal = new RenewalEntity
        {
            Id = 12,
            VpnAccountId = 3,
            SimultaneousUser = 2,
            TrafficLimit = 25 * StaticValues.BytesInGigLong,
            TimeLimitInDays = 30,
            CumulativeTrafficLeft = 45 * StaticValues.BytesInGigLong,
            ExpirationDate = DateTime.Now.AddDays(96),
        };

        var service = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.Xui);

        await service.SyncUserAndActive(Server, account, renewal);

        var pushed = api_moq.Clients.Single();
        pushed.SubId.Should().Be("8vqm1yozda71rnho");
        pushed.TgId.Should().Be("12345");
        pushed.Flow.Should().Be("xtls-rprx-vision");
    }

    [Fact]
    public async Task SyncUserAndActive_WipedClient_HealedWithAGeneratedSubId()
    {
        // Docs/46 D5: a client whose subId a previous push wiped (or a fresh
        // add) receives a generated one of x-ui's shape: 16 lowercase alphanumerics
        using var scope = App.Services.CreateScope();

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();

        api_moq.AddClient("User3", "old-live-uuid", 0, 0);
        api_moq.Clients.Single().SubId = null;

        var account = new VpnAccountEntity
        {
            Id = 3,
            RealmId = Server.RealmId,
            Username = "User3",
            VpnPassword = "4c1f3b2a-1111-2222-3333-444455556666",
        };

        var renewal = new RenewalEntity
        {
            Id = 12,
            VpnAccountId = 3,
            SimultaneousUser = 2,
            TrafficLimit = 25 * StaticValues.BytesInGigLong,
            TimeLimitInDays = 30,
            CumulativeTrafficLeft = 45 * StaticValues.BytesInGigLong,
            ExpirationDate = DateTime.Now.AddDays(96),
        };

        var service = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.Xui);

        await service.SyncUserAndActive(Server, account, renewal);

        var pushed = api_moq.Clients.Single();
        pushed.SubId.Should().NotBeNullOrWhiteSpace();
        pushed.SubId.Should().MatchRegex("^[a-z0-9]{16}$");
    }

    [Fact]
    public async Task SyncUserAndActive_NewClient_ReceivesAGeneratedSubId()
    {
        using var scope = App.Services.CreateScope();

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();

        var account = new VpnAccountEntity
        {
            Id = 3,
            RealmId = Server.RealmId,
            Username = "User3",
            VpnPassword = null!,
        };

        var renewal = new RenewalEntity
        {
            Id = 11,
            VpnAccountId = 3,
            SimultaneousUser = 1,
            TrafficLimit = 25 * StaticValues.BytesInGigLong,
            TimeLimitInDays = null,
        };

        var service = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.Xui);

        await service.SyncUserAndActive(Server, account, renewal);

        var added = api_moq.Clients.Single();
        added.SubId.Should().NotBeNullOrWhiteSpace();
        added.SubId.Should().MatchRegex("^[a-z0-9]{16}$");
    }

    [Fact]
    public async Task RemoveUsers_RemovesOnlyRequestedClients()
    {
        using var scope = App.Services.CreateScope();

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        api_moq.AddClient("User3", "uuid-1", 0, 0);
        api_moq.AddClient("User9", "uuid-9", 0, 0);

        var service = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.Xui);

        // the request also names a client the server does not have
        await service.RemoveUsers(Server, ["User3", "unknown.client"]);

        api_moq.Calls.Should().Equal("remove:User3");
        api_moq.Clients.Should().ContainSingle().Which.Email.Should().Be("User9");
    }

    [Fact]
    public async Task SweepDeactivateUsers_DisablesOnlyListedEnabledClients_AndReturnsThem()
    {
        using var scope = App.Services.CreateScope();

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        api_moq.AddClient("User3", "uuid-3", 0, 0);
        api_moq.AddClient("User4", "uuid-4", 0, 0);
        api_moq.AddClient("User9", "uuid-9", 0, 0);
        api_moq.AddClient("probe", "uuid-probe", 0, 0);
        api_moq.Clients[1].Enable = false;

        var service = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.Xui);

        var disabled = await service.SweepDeactivateUsers(Server, ["User3", "User4"]);

        disabled.Should().Equal("User3");
        api_moq.Calls.Should().Equal("update:User3");
        api_moq.Clients.Single(client => client.Email == "User3").Enable.Should().BeFalse();
        api_moq.Clients.Single(client => client.Email == "User4").Enable.Should().BeFalse();
        api_moq.Clients.Single(client => client.Email == "User9").Enable.Should().BeTrue();
        api_moq.Clients.Single(client => client.Email == "probe").Enable.Should().BeTrue();
    }

    [Fact]
    public async Task SweepDeactivateUsers_EmptyList_DoesNotTouchTheServer()
    {
        using var scope = App.Services.CreateScope();

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        api_moq.AddClient("User3", "uuid-3", 0, 0);
        api_moq.AddClient("probe", "uuid-probe", 0, 0);

        var service = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.Xui);

        var disabled = await service.SweepDeactivateUsers(Server, []);

        disabled.Should().BeEmpty();
        api_moq.Verify(api => api.ListClients(It.IsAny<ServerEntity>()), Times.Never);
        api_moq.Calls.Should().BeEmpty();
    }

    [Theory]
    [InlineData(TargetedPath.Deactivate, true, false)]
    [InlineData(TargetedPath.Activate, false, true)]
    [InlineData(TargetedPath.Remove, true, null)]
    public async Task TargetedPaths_DoNotDropVpnUsernamesLongerThanThePanelPattern(
        TargetedPath path, bool enabled_before, bool? enabled_after)
    {
        // a VPN username may run to 32 chars (Docs/22 D3) — wider than the panel pattern
        const string username = "abcdefghijklmnop_home";

        AccountBusiness.UsernamePattern().IsMatch(username).Should().BeFalse();

        using var scope = App.Services.CreateScope();

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        api_moq.AddClient(username, "uuid-1", 0, 0);
        api_moq.Clients.Single().Enable = enabled_before;

        var service = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.Xui);

        var task = path switch
        {
            TargetedPath.Deactivate => service.DeactivateUser(Server, [username]),
            TargetedPath.Activate => service.ActivateUser(Server, [username]),
            TargetedPath.Remove => service.RemoveUsers(Server, [username]),
            _ => throw new ArgumentOutOfRangeException(nameof(path), path, null),
        };

        await task;

        api_moq.Calls.Should().Equal($"{(path == TargetedPath.Remove ? "remove" : "update")}:{username}");

        if (enabled_after is not { } enabled)
        {
            api_moq.Clients.Should().BeEmpty();
        }
        else
        {
            api_moq.Clients.Single().Enable.Should().Be(enabled);
        }
    }

    public enum TargetedPath
    {
        Deactivate,
        Activate,
        Remove,
    }

    [Fact]
    public async Task ChangeVpnPassword_RotatesUuidAsPatchOnlyUpdate()
    {
        using var scope = App.Services.CreateScope();

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        var renewal_moq = scope.ServiceProvider.GetRequiredService<RenewalRepositoryMoq>();

        api_moq.AddClient("User3", "old-live-uuid", 400, 600);

        var seeded = api_moq.Clients.Single();
        seeded.TotalTrafficBytes = 26_843_545_600L;
        seeded.ExpiryTime = 1_760_000_000_000L;
        seeded.LimitIp = 3;
        seeded.Enable = true;

        var service = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.Xui);

        var result = await service.ChangeVpnPassword(Server, "User3", "4c1f3b2a-1111-2222-3333-444455556666");

        // the rotation returns the applied credential (Docs/16 D4 contract)
        result.Should().Be("4c1f3b2a-1111-2222-3333-444455556666");

        // patch-only: a single update keyed by the OLD live uuid, no traffic
        // reset and no renewal-anchor rewrite (unlike SyncUserAndActive)
        api_moq.Calls.Should().Equal("update:User3");
        api_moq.Verify(api => api.UpdateClient(It.IsAny<ServerEntity>(), "old-live-uuid",
            It.Is<XuiClientModel>(client => client.Uuid == "4c1f3b2a-1111-2222-3333-444455556666")), Times.Once);

        var rotated = api_moq.Clients.Single();
        rotated.Uuid.Should().Be("4c1f3b2a-1111-2222-3333-444455556666");
        rotated.TotalTrafficBytes.Should().Be(26_843_545_600L);
        rotated.ExpiryTime.Should().Be(1_760_000_000_000L);
        rotated.LimitIp.Should().Be(3);
        rotated.Enable.Should().BeTrue();

        api_moq.Counters["User3"].Should().Be((400, 600));

        renewal_moq.Verify(repository => repository.Save(It.IsAny<RenewalEntity>()), Times.Never);
    }

    [Fact]
    public async Task ChangeVpnPassword_DisabledClient_StaysDisabledAfterRotation()
    {
        using var scope = App.Services.CreateScope();

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();

        api_moq.AddClient("User3", "old-live-uuid", 0, 0);
        api_moq.Clients.Single().Enable = false;

        var service = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.Xui);

        await service.ChangeVpnPassword(Server, "User3", "new-uuid");

        // patch-only contract: rotation swaps the UUID and never flips enable —
        // re-activation is exclusively the sync/monitoring path's business
        api_moq.Clients.Single().Enable.Should().BeFalse();
        api_moq.Calls.Should().Equal("update:User3");
    }

    [Fact]
    public async Task ChangeVpnPassword_MissingClient_FailsLoudWithUserException()
    {
        using var scope = App.Services.CreateScope();

        var api_moq = scope.ServiceProvider.GetRequiredService<XuiApiMoq>();
        api_moq.AddClient("SomeoneElse", "uuid-1", 0, 0);

        var service = scope.ServiceProvider.GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.Xui);

        var action = () => service.ChangeVpnPassword(Server, "User3", "new-uuid");

        (await action.Should().ThrowAsync<UserException>())
            .Which.UserMessage.Should().Contain("شناسه‌ی اتصال شما روی سرور یافت نشد");
        api_moq.Calls.Should().BeEmpty();
    }
}
