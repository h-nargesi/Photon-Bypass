using FluentAssertions;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.JsonType;
using PhotonBypass.Infra.Radius;
using PhotonBypass.Mikrotik.Radius.Application;
using PhotonBypass.Mikrotik.Radius.Model;
using PhotonBypass.ServerBridge.Services;
using PhotonBypass.ServerBridge.Tik4net;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using tik4net.Objects;

namespace PhotonBypass.Test.Facts.Mikrotik;

[Collection(MikrotikBaseTestCollection.Name)]
[Trait(TestPrerequisite.Key, TestPrerequisite.Vm)]
public class SyncUserActiveInactiveRemoveTest : OutSourceLevelServiceInitializer
{
    private const string TestPackage1 = "Mikrotik-Base";

    private static readonly TestVmEndpoint Vm = TestVmOptions.Get(TestPackage1);

    private static readonly ServerEntity Server = new()
    {
        Name = "TestServer",
        IpAddress = Vm.Ip,
        OsType = Domain.Servers.Types.OperatingSystem.Mikrotik,
        Config = new ServerConfiguration
        {
            WebApiConfig = new WebApiConfig
            {
                HostName = Vm.Ip,
                Username = Vm.Username,
                Password = Vm.Password,
                Port = Vm.Port,
                Ssl = false,
            }
        }
    };

    [Fact]
    public async Task SimpleTest_SameStep_1()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<MikrotikInitializer>(TestPackage1, this);

        var account = new VpnAccountEntity
        {
            RealmId = 1,
            Username = "User01",
            VpnPassword = "User01",
        };

        var renewal = new RenewalEntity
        {
            SimultaneousUser = 1,
            TrafficLimit = 25 * StaticValues.BytesInGigLong,
            TimeLimitInDays = 10,
        };

        var service = scope.ServiceProvider
            .GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.UserManager);
        var handler = scope.ServiceProvider.GetRequiredService<ITik4NetHandler>();
        await service.SyncUserAndActive(Server, account, renewal);

        using var connection = await handler.ConnectTo(Server);

        bool result;
        var limitation_names = new HashSet<string>();

        // Check Speed
        if (renewal.RateLimitInMeg.HasValue)
        {
            result = connection.GetRateLimit(renewal.RateLimitInMeg.Value, renewal.RateLimitBurstInMeg, out var limitation);
            Assert.True(result);
            Assert.NotNull(limitation);

            limitation_names.Add(limitation.Name);
        }

        // Check Traffic
        if (renewal.TrafficLimit.HasValue)
        {
            result = connection.GetTrafficLimit(renewal.TrafficLimit.Value, out var limitation);
            Assert.True(result);
            Assert.NotNull(limitation);

            limitation_names.Add(limitation.Name);
        }

        result = connection.GetProfile(renewal.TimeLimitInDays, renewal.TrafficLimit, renewal.RateLimitInMeg,
            renewal.RateLimitBurstInMeg, first_auth: false, renewal.SimultaneousUser, out var profile);
        Assert.True(result);
        Assert.NotNull(profile);

        connection.GetLimitationAssignment(profile.Name, limitation_names, out var adding_list, out var removing_list);
        Assert.Empty(adding_list);
        Assert.Empty(removing_list);

        // check user
        var user = connection.GetUser(account.Username);
        Assert.NotNull(user);

        // assign user to profile
        var assign = connection.LoadList<UserProfileModel>(
            TikParam.Equal<UserProfileModel>(nameof(UserProfileModel.Username), user.Name),
            TikParam.Equal<UserProfileModel>(nameof(UserProfileModel.Profile), profile.Name));
        Assert.NotNull(assign);

        var data = connection.LoadList<UserProfileModel>(
            TikParam.Greater<UserProfileModel>(nameof(UserProfileModel.EndTime), DateTime.Now.ToString("s"))).ToList();
        Assert.NotNull(data);

        // change password
        Assert.Equal(account.VpnPassword, user.Password);
        await service.ChangeVpnPassword(Server, account.Username, "new-password");
        user = connection.GetUser(account.Username);
        Assert.NotNull(user);
        Assert.Equal(account.Username, user.Name);
        Assert.Equal("new-password", user.Password);
    }

    [Fact]
    public async Task SimpleTest_SameStep_2()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<MikrotikInitializer>(TestPackage1, this);

        var account = new VpnAccountEntity
        {
            RealmId = 1,
            Username = "User01",
            VpnPassword = "User01",
        };

        var second = new VpnAccountEntity
        {
            RealmId = 1,
            Username = "User02",
            VpnPassword = "User02",
        };

        var renewal = new RenewalEntity
        {
            SimultaneousUser = 1,
            TrafficLimit = 25 * StaticValues.BytesInGigLong,
            TimeLimitInDays = 10,
        };

        var service = scope.ServiceProvider
            .GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.UserManager);
        var handler = scope.ServiceProvider.GetRequiredService<ITik4NetHandler>();
        await service.SyncUserAndActive(Server, account, renewal);
        await service.SyncUserAndActive(Server, second, renewal);

        using var connection = await handler.ConnectTo(Server);

        bool result;
        var limitation_names = new HashSet<string>();

        // Check Speed
        if (renewal.RateLimitInMeg.HasValue)
        {
            result = connection.GetRateLimit(renewal.RateLimitInMeg.Value, renewal.RateLimitBurstInMeg, out var limitation);
            Assert.True(result);
            Assert.NotNull(limitation);

            limitation_names.Add(limitation.Name);
        }

        // Check Traffic
        if (renewal.TrafficLimit.HasValue)
        {
            result = connection.GetTrafficLimit(renewal.TrafficLimit.Value, out var limitation);
            Assert.True(result);
            Assert.NotNull(limitation);

            limitation_names.Add(limitation.Name);
        }

        result = connection.GetProfile(renewal.TimeLimitInDays, renewal.TrafficLimit, renewal.RateLimitInMeg,
            renewal.RateLimitBurstInMeg, first_auth: false, renewal.SimultaneousUser, out var profile);
        Assert.True(result);
        Assert.NotNull(profile);

        connection.GetLimitationAssignment(profile.Name, limitation_names, out var adding_list, out var removing_list);
        Assert.Empty(adding_list);
        Assert.Empty(removing_list);

        // check user
        var user = connection.GetUser(second.Username);
        Assert.NotNull(user);
        Assert.Equal(second.Username, user.Name);
        Assert.False(user.Disabled);

        user = connection.GetUser(account.Username);
        Assert.NotNull(user);
        Assert.Equal(account.Username, user.Name);
        Assert.False(user.Disabled);

        // assign user to profile
        var assign = connection.LoadList<UserProfileModel>(
            TikParam.Equal<UserProfileModel>(nameof(UserProfileModel.Username), user.Name),
            TikParam.Equal<UserProfileModel>(nameof(UserProfileModel.Profile), profile.Name));
        Assert.NotNull(assign);

        var data = connection.LoadList<UserProfileModel>(
            TikParam.Greater<UserProfileModel>(nameof(UserProfileModel.EndTime), DateTime.Now.ToString("s"))).ToList();
        Assert.NotNull(data);

        // inactive
        await service.DeactivateUser(Server, [account.Username, second.Username]);
        
        user = connection.GetUser(second.Username);
        Assert.NotNull(user);
        Assert.Equal(second.Username, user.Name);
        Assert.True(user.Disabled);

        user = connection.GetUser(account.Username);
        Assert.NotNull(user);
        Assert.Equal(account.Username, user.Name);
        Assert.True(user.Disabled);

        // inactive exception
        await service.SyncUserAndActive(Server, account, renewal);
        await service.SyncUserAndActive(Server, second, renewal);
        
        user = connection.GetUser(second.Username);
        Assert.NotNull(user);
        Assert.Equal(second.Username, user.Name);
        Assert.False(user.Disabled);

        user = connection.GetUser(account.Username);
        Assert.NotNull(user);
        Assert.Equal(account.Username, user.Name);
        Assert.False(user.Disabled);
        
        // sweep: only the listed panel account is disabled
        var swept = await service.SweepDeactivateUsers(Server, [second.Username]);

        swept.Should().Equal(second.Username);
        
        user = connection.GetUser(second.Username);
        Assert.NotNull(user);
        Assert.Equal(second.Username, user.Name);
        Assert.True(user.Disabled);

        user = connection.GetUser(account.Username);
        Assert.NotNull(user);
        Assert.Equal(account.Username, user.Name);
        Assert.False(user.Disabled);

        // remove
        await service.RemoveUsers(Server, [account.Username]);
        
        user = connection.GetUser(second.Username);
        Assert.NotNull(user);
        Assert.Equal(second.Username, user.Name);
        Assert.True(user.Disabled);

        user = connection.GetUser(account.Username);
        Assert.Null(user);
    }

    [Fact]
    public async Task NonMultipleTraffic_AndRealRate_CreateExactLimitations()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<MikrotikInitializer>(TestPackage1, this);

        var account = new VpnAccountEntity
        {
            RealmId = 1,
            Username = "User01",
            VpnPassword = "User01",
        };

        // 40G is not a multiple of 25 — the removed adapter checks used to
        // break this settlement right after the wallet CAS (Docs/37 bug 1)
        var renewal = new RenewalEntity
        {
            SimultaneousUser = 1,
            TrafficLimit = 40 * StaticValues.BytesInGigLong,
            TimeLimitInDays = 10,
            RateLimitInMeg = 16,
        };

        var service = scope.ServiceProvider
            .GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.UserManager);
        var handler = scope.ServiceProvider.GetRequiredService<ITik4NetHandler>();
        await service.SyncUserAndActive(Server, account, renewal);

        using var connection = await handler.ConnectTo(Server);

        // the speed limitation carries the requested rate, not the old "2M"
        // hardcode (Docs/37 bug 2) — RouterOS prints it back in its own
        // canonical unit, so the value is compared, not the raw string
        Assert.True(connection.GetRateLimit(renewal.RateLimitInMeg.Value, renewal.RateLimitBurstInMeg, out var speed_limitation));
        Assert.NotNull(speed_limitation);
        Assert.Equal(16_000_000, RateBytes(speed_limitation.RateLimitRx));
        Assert.Equal(16_000_000, RateBytes(speed_limitation.RateLimitTx));

        // the traffic limitation is named in whole gigabytes and keeps the
        // exact byte value as the transfer limit
        Assert.True(connection.GetTrafficLimit(renewal.TrafficLimit.Value, out var traffic_limitation));
        Assert.NotNull(traffic_limitation);
        Assert.Equal("limit-traffic-40GB", traffic_limitation.Name);
        Assert.Equal(renewal.TrafficLimit.Value, traffic_limitation.TransferLimit);
        Assert.Equal("limit-speed-16Mb", speed_limitation.Name);

        // the profile carries the same labels and both limitations are assigned
        var limitation_names = new HashSet<string> { speed_limitation.Name, traffic_limitation.Name };

        Assert.True(connection.GetProfile(renewal.TimeLimitInDays, renewal.TrafficLimit, renewal.RateLimitInMeg, renewal.RateLimitBurstInMeg, first_auth: false, renewal.SimultaneousUser, out var profile));
        Assert.NotNull(profile);
        Assert.Equal("profile-u1-tr40G-ex10d-sp16M-as", profile.Name);

        connection.GetLimitationAssignment(profile.Name, limitation_names, out var adding_list, out var removing_list);
        Assert.Empty(adding_list);
        Assert.Empty(removing_list);
    }

    [Fact]
    public async Task BurstRate_CreatesTheCombinedLimitation_AndAssignsItToTheProfile()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<MikrotikInitializer>(TestPackage1, this);

        var account = new VpnAccountEntity
        {
            RealmId = 1,
            Username = "User01",
            VpnPassword = "User01",
        };

        // base 4 / burst 8: the shape of the operator's limit-speed-open-8to4
        // row in Archive/limitation-14050913-example.rsc (Docs/37 D6)
        var renewal = new RenewalEntity
        {
            SimultaneousUser = 1,
            TimeLimitInDays = 30,
            RateLimitInMeg = 4,
            RateLimitBurstInMeg = 8,
        };

        var service = scope.ServiceProvider
            .GetRequiredKeyedService<IInfraAccountRadiusSyncService>(RadiusType.UserManager);
        var handler = scope.ServiceProvider.GetRequiredService<ITik4NetHandler>();
        await service.SyncUserAndActive(Server, account, renewal);

        using var connection = await handler.ConnectTo(Server);

        Assert.True(connection.GetRateLimit(renewal.RateLimitInMeg.Value, renewal.RateLimitBurstInMeg, out var limitation));
        Assert.NotNull(limitation);
        Assert.Equal("limit-speed-8Mb-4Mb", limitation.Name);

        // symmetric rx/tx: rate = base, burst = 8M, threshold = base, time = 20s
        Assert.Equal(4_000_000, RateBytes(limitation.RateLimitRx));
        Assert.Equal(4_000_000, RateBytes(limitation.RateLimitTx));
        Assert.Equal(8_000_000, RateBytes(limitation.RateLimitBurstRx));
        Assert.Equal(8_000_000, RateBytes(limitation.RateLimitBurstTx));
        Assert.Equal(4_000_000, RateBytes(limitation.RateLimitBurstThresholdRx));
        Assert.Equal(4_000_000, RateBytes(limitation.RateLimitBurstThresholdTx));
        Assert.Equal("20s", limitation.RateLimitBurstTimeRx);
        Assert.Equal("20s", limitation.RateLimitBurstTimeTx);

        // the profile carries the burst suffix and the limitation is assigned
        Assert.True(connection.GetProfile(renewal.TimeLimitInDays, renewal.TrafficLimit,
            renewal.RateLimitInMeg, renewal.RateLimitBurstInMeg, first_auth: false, renewal.SimultaneousUser, out var profile));
        Assert.NotNull(profile);
        Assert.Equal("profile-u1-ex30d-sp8M4M-as", profile.Name);

        connection.GetLimitationAssignment(profile.Name, [limitation.Name], out var adding_list, out var removing_list);
        Assert.Empty(adding_list);
        Assert.Empty(removing_list);

        // and the user rides the profile
        var assign = connection.LoadList<UserProfileModel>(
            TikParam.Equal<UserProfileModel>(nameof(UserProfileModel.Username), account.Username),
            TikParam.Equal<UserProfileModel>(nameof(UserProfileModel.Profile), profile.Name));
        Assert.NotNull(assign);
    }

    /// <summary>
    /// RouterOS prints a rate back in its canonical unit (16000000, 16000000B
    /// or 16M for the same value), so the test parses whichever form it gets.
    /// </summary>
    private static long RateBytes(string? raw)
    {
        raw.Should().NotBeNullOrEmpty();

        var digits = new string(raw!.TakeWhile(char.IsDigit).ToArray());
        var value = long.Parse(digits);

        if (raw.Contains('M')) return value * 1_000_000;
        if (raw.Contains('K')) return value * 1_000;
        if (raw.Contains('G')) return value * 1_000_000_000;

        return value;
    }
}