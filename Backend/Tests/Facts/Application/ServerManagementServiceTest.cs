using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Moq;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Management;
using PhotonBypass.Domain.Management.Model;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Servers.Entity;
using PhotonBypass.Domain.Servers.Types;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;
using PhotonBypass.Test.Mock.MockOutSource;
using static PhotonBypass.StaticValues;
using OperatingSystem = PhotonBypass.Domain.Servers.Types.OperatingSystem;

namespace PhotonBypass.Test.Facts.Application;

public partial class ServerManagementServiceTest : UnitLevelServiceInitializer
{
    private const double RateBytesPerMegabit = 125_000;

    private const double WindowSeconds = 30 * 24 * 60 * 60;

    [Fact]
    public async Task GetAvailableRealm_Check()
    {
        using var scope = App.Services.CreateScope();

        await MaterializeEntitlements(scope);
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        var realm = await manager.GetAvailableRealm();

        Assert.NotNull(realm);
        Assert.Equal(3, realm.Id);
    }

    [Fact]
    public async Task GetAvailableRealm_AllRealmsFull_ThrowsUserException()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();

        server_moq
            .Setup(x => x.GetAllActiveNasInRealm(It.IsAny<IEnumerable<int>>()))
            .ReturnsAsync(new Dictionary<int, List<ServerEntity>>());

        await Assert.ThrowsAsync<UserException>(() => manager.GetAvailableRealm());
    }

    [Fact]
    public async Task GetAvailableRealm_ZeroEffectiveCapacity_RealmsSkipped()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();

        server_moq
            .Setup(x => x.GetAllActiveNasInRealm(It.IsAny<IEnumerable<int>>()))
            .ReturnsAsync(new Dictionary<int, List<ServerEntity>>
            {
                // realm 3 (the default winner) closed by zero capacity, realm 1 stays open
                [3] = [NewNas(31, 3, capacity_bytes: 0)],
                [1] = [NewNas(11, 1, capacity_bytes: 110)],
            });

        var realm = await manager.GetAvailableRealm();

        Assert.NotNull(realm);
        Assert.Equal(1, realm.Id);
    }

    [Fact]
    public async Task GetAvailableRealm_XuiClientGateFull_LowestDemandRealmSkipped()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();

        server_moq
            .Setup(x => x.GetAllActiveNasInRealm(It.IsAny<IEnumerable<int>>()))
            .ReturnsAsync(new Dictionary<int, List<ServerEntity>>
            {
                // realm 3 keeps by far the lower demand rate, but its single x-ui slot is taken
                [3] = [NewXuiNas(31, 3, max_clients: 1, capacity_bytes: 150)],
                [1] = [NewNas(11, 1, capacity_bytes: 110)],
            });

        UsePlanStates(scope,
            NewPlan(realm_id: 1, traffic_limit: 100 * BytesInGigLong, days: 30),
            NewPlan(realm_id: 3, traffic_limit: BytesInGigLong, days: 30, username: "User3", id: 13));

        var realm = await manager.GetAvailableRealm();

        Assert.NotNull(realm);
        Assert.Equal(1, realm.Id);
    }

    [Fact]
    public async Task GetAvailableRealm_TwoXuiServers_TheSmallerCapBinds()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();

        server_moq
            .Setup(x => x.GetAllActiveNasInRealm(It.IsAny<IEnumerable<int>>()))
            .ReturnsAsync(new Dictionary<int, List<ServerEntity>>
            {
                // caps 5 and 2: every account lands on both servers, so min = 2 binds
                [3] = [NewXuiNas(31, 3, max_clients: 5), NewXuiNas(32, 3, max_clients: 2, capacity_bytes: 150)],
                [1] = [NewNas(11, 1, capacity_bytes: 110)],
            });

        UsePlanStates(scope,
            NewPlan(realm_id: 1, traffic_limit: 100 * BytesInGigLong, days: 30),
            NewPlan(realm_id: 3, traffic_limit: BytesInGigLong, days: 30, username: "User3", id: 13),
            NewPlan(realm_id: 3, traffic_limit: BytesInGigLong, days: 30, username: "User4", id: 14),
            NewPlan(realm_id: 3, traffic_limit: BytesInGigLong, days: 30, username: "User5", id: 15));

        var realm = await manager.GetAvailableRealm();

        Assert.NotNull(realm);
        Assert.Equal(1, realm.Id);

        var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

        Assert.Equal(2, states[3].EffectiveMaxClients);
        Assert.Equal(3, states[3].ActiveClients);
        Assert.False(states[3].IsSelectableForAssignment);
        Assert.Null(states[1].EffectiveMaxClients);
        Assert.True(states[1].IsSelectableForAssignment);
    }

    [Fact]
    public async Task GetAvailableRealm_UncappedXuiServer_GateStaysOff()
    {
        // T4-B: null and zero caps are both gate-off — behavior stays exactly today's
        foreach (var disabled_cap in new int?[] { null, 0 })
        {
            using var scope = App.Services.CreateScope();
            var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
            var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();

            server_moq
                .Setup(x => x.GetAllActiveNasInRealm(It.IsAny<IEnumerable<int>>()))
                .ReturnsAsync(new Dictionary<int, List<ServerEntity>>
                {
                    [3] = [NewXuiNas(31, 3, max_clients: disabled_cap, capacity_bytes: 150)],
                    [1] = [NewNas(11, 1, capacity_bytes: 110)],
                });

            UsePlanStates(scope,
                NewPlan(realm_id: 1, traffic_limit: 100 * BytesInGigLong, days: 30),
                NewPlan(realm_id: 3, traffic_limit: BytesInGigLong, days: 30, username: "User3", id: 13),
                NewPlan(realm_id: 3, traffic_limit: BytesInGigLong, days: 30, username: "User4", id: 14));

            var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

            Assert.Null(states[3].EffectiveMaxClients);
            Assert.Equal(2, states[3].ActiveClients);
            Assert.True(states[3].IsSelectableForAssignment);

            // lowest demand rate wins untouched
            var realm = await manager.GetAvailableRealm();

            Assert.NotNull(realm);
            Assert.Equal(3, realm.Id);
        }
    }

    [Fact]
    public async Task GetDefaultCertificate_MultiRealm()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var server_repo = scope.ServiceProvider.GetRequiredService<IServerRepository>();

        var context = await manager.GetDefaultCertificate(null);
        var nas_domain_list = await server_repo.GetAllActiveNasDomainInRealm(null);
        var remotes = string.Join("\n", nas_domain_list.Select(domain => $"remote {domain}"));

        Assert.NotNull(context);

        var text_file = Encoding.UTF8.GetString(context.CertFile);

        Assert.Contains("setenv FRIENDLY_NAME \"All\"", text_file);
        Assert.Contains(remotes, text_file);
    }

    [Fact]
    public async Task GetDefaultCertificate_SingleRealm()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var server_repo = scope.ServiceProvider.GetRequiredService<IServerRepository>();

        var context = await manager.GetDefaultCertificate(1);
        var nas_domain_list = await server_repo.GetAllActiveNasDomainInRealm(1);
        var remotes = string.Join("\n", nas_domain_list.Select(domain => $"remote {domain}"));

        Assert.NotNull(context);

        var text_file = Encoding.UTF8.GetString(context.CertFile);

        // the customer sees the realm title, never the system identifier (Docs/24 D5)
        Assert.Equal("سرور تست ۱", context.Realm);
        Assert.Contains("setenv FRIENDLY_NAME \"سرور تست ۱\"", text_file);
        Assert.DoesNotContain("Realm-LO-1", text_file);
        Assert.Contains(remotes, text_file);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task GetDefaultCertificate_UntitledRealm_FallsBackToName(string? title)
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var realm_moq = scope.ServiceProvider.GetRequiredService<RealmRepositoryMoq>();

        realm_moq.Setup(repo => repo.GetByIds(It.IsAny<List<int>>()))
            .ReturnsAsync(new Dictionary<int, RealmEntity> { [1] = NewRealm(1, "Realm-FB", title) });

        var context = await manager.GetDefaultCertificate(1);

        Assert.NotNull(context);
        Assert.Equal("Realm-FB", context.Realm);
        Assert.Contains("setenv FRIENDLY_NAME \"Realm-FB\"", Encoding.UTF8.GetString(context.CertFile));
    }

    [Fact]
    public async Task GetDefaultCertificate_HostileTitle_CannotBreakTheConfigLine()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var realm_moq = scope.ServiceProvider.GetRequiredService<RealmRepositoryMoq>();

        // quotes, a backslash, a tab and a newline would end the string or start a new directive
        realm_moq.Setup(repo => repo.GetByIds(It.IsAny<List<int>>()))
            .ReturnsAsync(new Dictionary<int, RealmEntity>
            {
                [1] = NewRealm(1, "Realm-HX", "Ge\"rman\tSer\\ver\n01"),
            });

        var context = await manager.GetDefaultCertificate(1);

        Assert.NotNull(context);

        var text_file = Encoding.UTF8.GetString(context.CertFile);

        Assert.Contains("setenv FRIENDLY_NAME \"GermanServer01\"", text_file);
        Assert.DoesNotContain("Ge\"rman", text_file);
    }

    [Fact]
    public async Task UpdateTrafficData()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var traffic_repo_mock = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();

        var saved = false;
        traffic_repo_mock.OnBachSave += records =>
        {
            saved = true;
            Assert.NotNull(records);
            // 6 sessions unknown to the database + 9 rows updated in place
            // (EndSession/Data stamps); the equal rows are skipped entirely.
            Assert.Equal(15, records.Count());
        };

        await manager.UpdateTrafficData();

        Assert.True(saved);
    }

    [Fact]
    public async Task UpdateTrafficData_SecondCycleWithSameSessions_DoesNotInsertDuplicates()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var traffic_repo_mock = scope.ServiceProvider.GetRequiredService<TrafficDataRepositoryMoq>();

        var original_ids = traffic_repo_mock.Data.Select(traffic => traffic.Id).ToHashSet();

        var first_cycle = true;
        var second_cycle_save_count = 0;

        traffic_repo_mock.OnBachSave += records =>
        {
            if (!first_cycle) second_cycle_save_count += records.Count();
        };

        await manager.UpdateTrafficData();

        first_cycle = false;

        var row_count_after_first_cycle = traffic_repo_mock.Data.Count;

        await manager.UpdateTrafficData();

        // no new rows in the second cycle: every fetched session matched its row
        Assert.Equal(row_count_after_first_cycle, traffic_repo_mock.Data.Count);
        Assert.Equal(0, second_cycle_save_count);

        // existing rows were updated in place, not replaced by new inserts
        Assert.True(original_ids.IsSubsetOf(traffic_repo_mock.Data.Select(traffic => traffic.Id)));

        // (NasId, SessionId) is unique after two consecutive sync cycles
        Assert.All(
            traffic_repo_mock.Data.GroupBy(traffic => (traffic.NasId, traffic.SessionId)),
            group => Assert.Equal(1, group.Count()));
    }

    [Fact]
    public async Task CheckUserServerBalance_Check()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var social_moq = scope.ServiceProvider.GetRequiredService<SocialMediaServiceMoq>();

        IReadOnlyList<string>? reported_alarms = null;
        social_moq.OnAlarmServerCapacity += alarms => reported_alarms = alarms;

        await manager.CheckUserServerBalance();

        Assert.NotNull(reported_alarms);
        Assert.NotEmpty(reported_alarms);

        // observed usage in the mock data (505/110, 569/150, 694/100 bytes) is far above 90%
        Assert.All(reported_alarms, alarm => Assert.Contains("Low Capacity", alarm));

        var names = string.Join('|', reported_alarms);
        Assert.Contains("Realm-LO-1", names);
        Assert.Contains("Realm-LO-3", names);
        Assert.Contains("Realm-LO-4", names);

        Assert.All(reported_alarms, alarm =>
        {
            var match = CapacityAlarmPattern().Match(alarm);
            Assert.True(match.Success, alarm);
            Assert.True(double.TryParse(match.Groups[1].Value, out _), alarm);
            Assert.True(long.TryParse(match.Groups[2].Value, out _), alarm);
        });
    }

    [Fact]
    public async Task CheckUserServerBalance_ZeroEffectiveCapacity_RealmAlarmedNoMore()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var social_moq = scope.ServiceProvider.GetRequiredService<SocialMediaServiceMoq>();

        await manager.SetRealmCapacityOverride(4, 0);

        IReadOnlyList<string>? reported_alarms = null;
        social_moq.OnAlarmServerCapacity += alarms => reported_alarms = alarms;

        await manager.CheckUserServerBalance();

        Assert.NotNull(reported_alarms);
        Assert.All(reported_alarms, alarm => Assert.DoesNotContain("Realm-LO-4", alarm));
    }

    [Fact]
    public async Task CheckUserServerBalance_ClientCountAtCapThreshold_Alarms()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        var social_moq = scope.ServiceProvider.GetRequiredService<SocialMediaServiceMoq>();

        server_moq
            .Setup(x => x.GetAllActiveNasInRealm(It.IsAny<IEnumerable<int>>()))
            .ReturnsAsync(new Dictionary<int, List<ServerEntity>>
            {
                [3] = [NewXuiNas(31, 3, max_clients: 10, capacity_bytes: 150)],
                [1] = [NewNas(11, 1, capacity_bytes: 110)],
            });

        // 9 accounts on a cap of 10 = exactly the 90% threshold (distinct
        // account ids — the entitlement join keys plans per account, Docs/50 phase 5)
        var plans = new List<PlanStateEntity>
            { NewPlan(realm_id: 1, traffic_limit: BytesInGigLong, days: 30, username: "UserR1", id: 21) };
        plans.AddRange(Enumerable.Range(1, 9)
            .Select(i => NewPlan(realm_id: 3, traffic_limit: BytesInGigLong, days: 30, username: $"User{i}", id: 30 + i)));

        UsePlanStates(scope, [.. plans]);

        IReadOnlyList<string>? reported_alarms = null;
        social_moq.OnAlarmServerCapacity += alarms => reported_alarms = alarms;

        await manager.CheckUserServerBalance();

        Assert.NotNull(reported_alarms);
        Assert.Contains(reported_alarms,
            alarm => alarm.Contains("Low Capacity (clients)") && alarm.Contains("Realm-LO-3"));
    }

    [Fact]
    public async Task CheckUserServerBalance_ClientCountBelowCapThreshold_NoClientAlarm()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();
        var social_moq = scope.ServiceProvider.GetRequiredService<SocialMediaServiceMoq>();

        server_moq
            .Setup(x => x.GetAllActiveNasInRealm(It.IsAny<IEnumerable<int>>()))
            .ReturnsAsync(new Dictionary<int, List<ServerEntity>>
            {
                [3] = [NewXuiNas(31, 3, max_clients: 10, capacity_bytes: 150)],
                [1] = [NewNas(11, 1, capacity_bytes: 110)],
            });

        // 8 accounts on a cap of 10 = 80% — below the threshold (distinct ids, Docs/50 phase 5)
        var plans = new List<PlanStateEntity>
            { NewPlan(realm_id: 1, traffic_limit: BytesInGigLong, days: 30, username: "UserR1", id: 21) };
        plans.AddRange(Enumerable.Range(1, 8)
            .Select(i => NewPlan(realm_id: 3, traffic_limit: BytesInGigLong, days: 30, username: $"User{i}", id: 30 + i)));

        UsePlanStates(scope, [.. plans]);

        IReadOnlyList<string>? reported_alarms = null;
        social_moq.OnAlarmServerCapacity += alarms => reported_alarms = alarms;

        await manager.CheckUserServerBalance();

        Assert.NotNull(reported_alarms);
        Assert.DoesNotContain(reported_alarms, alarm => alarm.Contains("(clients)"));
    }

    [Fact]
    public async Task GetRealmsCapacityState_ObservedUsage_IsThirtyDaySumNotSessionAverage()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

        Assert.True(states.ContainsKey(1));
        // NasId=1 rows: (100+5) + (90+74) + (120+50) + (65+1) = 505 total in the window,
        // the old metric averaged per-session instead of summing the window
        Assert.Equal(505, states[1].ObservedUsageBytes);
        Assert.Equal(110, states[1].ComputedCapacityBytes);
        Assert.Equal(110, states[1].EffectiveCapacityBytes);
        Assert.Null(states[1].OverrideBytes);
    }

    [Fact]
    public async Task GetRealmsCapacityState_QuotaOnlyPlan_ScalesToThirtyDayWindow()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        UsePlanStates(scope, NewPlan(realm_id: 3, traffic_limit: 10 * BytesInGigLong, days: 30));

        var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

        Assert.Equal(10 * BytesInGigLong, states[3].DemandBytes);
        Assert.Equal((10 * BytesInGigLong) / 150.0, states[3].Rate);
    }

    [Fact]
    public async Task GetRealmsCapacityState_RateOnlyPlan_UsesRateCeiling()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        UsePlanStates(scope, NewPlan(realm_id: 3, rate_limit_meg: 8, users: 2));

        var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

        Assert.Equal(8 * RateBytesPerMegabit * WindowSeconds * 2, states[3].DemandBytes);
    }

    [Fact]
    public async Task GetRealmsCapacityState_QuotaAndRate_TakesTheMinimum()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        // quota bound = 100 GiB/30d, rate bound = 8 Mbps * 2 users is far larger: min = quota
        UsePlanStates(scope, NewPlan(realm_id: 3, traffic_limit: 100 * BytesInGigLong, days: 30, rate_limit_meg: 8, users: 2));

        var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

        Assert.Equal(100 * BytesInGigLong, states[3].DemandBytes);
    }

    [Fact]
    public async Task GetRealmsCapacityState_RateLimited_UnlimitedConnections_QuotaDecides()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        // no connection count, no rate ceiling (Docs/24 D9): the quota bound is the demand
        UsePlanStates(scope, NewPlan(realm_id: 3, traffic_limit: 100 * BytesInGigLong, days: 30, rate_limit_meg: 8, users: null));

        var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

        Assert.Equal(100 * BytesInGigLong, states[3].DemandBytes);
    }

    [Fact]
    public async Task GetRealmsCapacityState_RateLimited_UnlimitedConnections_QuotaAboveOneConnection_IsNotCapped()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        // a single 8 Mbps connection carries about 2.36 TiB in the window; the
        // quota is larger and is not capped by a rate that unlimited users do not share
        const long quota = 3L * 1024 * BytesInGigLong;

        UsePlanStates(scope, NewPlan(realm_id: 3, traffic_limit: quota, days: 30, rate_limit_meg: 8, users: null));

        var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

        Assert.Equal(quota, states[3].DemandBytes);
    }

    [Fact]
    public async Task GetRealmsCapacityState_RateLimited_UnlimitedConnections_WithoutQuota_FallsBackToConfiguredDemand()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        // nothing bounds this plan: the unmetered default applies to it like to any other
        UsePlanStates(scope, NewPlan(realm_id: 3, rate_limit_meg: 8, users: null));

        var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

        Assert.Equal(25 * BytesInGigLong, states[3].DemandBytes);
    }

    [Fact]
    public async Task GetRealmsCapacityState_UnlimitedPlan_FallsBackToConfiguredDemand()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        UsePlanStates(scope, NewPlan(realm_id: 3));

        var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

        Assert.Equal(25 * BytesInGigLong, states[3].DemandBytes);
    }

    [Fact]
    public async Task GetRealmsCapacityState_QuotaWithoutWindow_FallsBackToConfiguredDemand()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        // traffic quota without a time window has an unknown monthly rate: use the fallback
        UsePlanStates(scope, NewPlan(realm_id: 3, traffic_limit: 10 * BytesInGigLong, days: null));

        var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

        Assert.Equal(25 * BytesInGigLong, states[3].DemandBytes);
    }

    [Fact]
    public async Task GetRealmsCapacityState_PlanDemand_CountedOnlyUnderItsRealm()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        // Docs/22 §2: VpnAccount.RealmId is NOT NULL — the unrestricted
        // bucket-0 fan-out is gone, demand lands on the plan's realm only
        UsePlanStates(scope, NewPlan(realm_id: 1, traffic_limit: BytesInGigLong, days: 30));

        var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

        Assert.Equal([1, 3, 4], states.Keys.Order().ToArray());
        Assert.Equal(BytesInGigLong, states[1].DemandBytes);
        Assert.Equal(0, states[3].DemandBytes);
        Assert.Equal(0, states[4].DemandBytes);
    }

    [Fact]
    public async Task GetRealmsCapacityState_ActiveClient_CountedOnlyUnderItsRealm()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        // T4-C: PlanState is one row per account and the account's realm is
        // VpnAccount.RealmId — each client is counted once, under its own realm
        UsePlanStates(scope,
            NewPlan(realm_id: 1, traffic_limit: BytesInGigLong, days: 30),
            NewPlan(realm_id: 3, traffic_limit: BytesInGigLong, days: 30, username: "User3", id: 13));

        var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

        Assert.Equal([1, 3, 4], states.Keys.Order().ToArray());
        Assert.Equal(1, states[1].ActiveClients);
        Assert.Equal(1, states[3].ActiveClients);
        Assert.Equal(0, states[4].ActiveClients);
    }

    [Fact]
    public async Task GetRealmsCapacityState_NoDemand_RateIsZeroButEligible()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        UsePlanStates(scope);

        var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

        Assert.All(states.Values, state =>
        {
            Assert.Equal(0, state.DemandBytes);
            Assert.Equal(0, state.Rate);
            Assert.True(state.IsEligibleForAssignment);
        });
    }

    [Fact]
    public async Task GetRealmsCapacityState_ExpiredAndExhaustedPlansExcluded()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        UsePlanStates(scope,
            NewPlan(realm_id: 3, traffic_limit: BytesInGigLong, days: 30, expired: true, id: 11),
            NewPlan(realm_id: 3, traffic_limit: BytesInGigLong, days: 30, traffic_left: 0, id: 12),
            NewPlan(realm_id: 3, traffic_limit: BytesInGigLong, days: 30, inactive: true, id: 13),
            NewPlan(realm_id: 3, traffic_limit: BytesInGigLong, days: 30, id: 14));

        var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

        Assert.Equal(BytesInGigLong, states[3].DemandBytes);
    }

    [Fact]
    public async Task GetRealmsCapacityState_PlanOnInactiveRealm_DoesNotLeakIntoCapacityList()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        // realm 2 is inactive in the mock data: its plan demand must disappear
        UsePlanStates(scope, NewPlan(realm_id: 2, traffic_limit: BytesInGigLong, days: 30));

        var states = await manager.GetRealmsCapacityState();

        Assert.DoesNotContain(states, s => s.RealmId == 2);
        Assert.All(states, s => Assert.Equal(0, s.DemandBytes));
    }

    [Fact]
    public async Task SetRealmCapacityOverride_NegativeValue_ThrowsWithoutUpdate()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var realm_moq = scope.ServiceProvider.GetRequiredService<RealmRepositoryMoq>();

        var action = () => manager.SetRealmCapacityOverride(3, -1);

        await action.Should().ThrowAsync<UserException>();
        realm_moq.Verify(repo => repo.SetCapacityOverride(It.IsAny<int>(), It.IsAny<long?>()), Times.Never);
    }

    [Fact]
    public async Task SetRealmCapacityOverride_UnknownRealm_Throws()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        var action = () => manager.SetRealmCapacityOverride(9900, 100);

        await action.Should().ThrowAsync<UserException>();
    }

    [Fact]
    public async Task SetRealmCapacityOverride_PositiveValue_ReplacesCapacityAbsolutely()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var realm_moq = scope.ServiceProvider.GetRequiredService<RealmRepositoryMoq>();

        UsePlanStates(scope, NewPlan(realm_id: 3, traffic_limit: BytesInGigLong, days: 30));

        var result = await manager.SetRealmCapacityOverride(3, 10 * BytesInGigLong);

        Assert.Equal(2, result.Code / 100);
        realm_moq.Verify(repo => repo.SetCapacityOverride(3, 10 * BytesInGigLong), Times.Once);

        var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

        Assert.Equal(150, states[3].ComputedCapacityBytes);
        Assert.Equal(10 * BytesInGigLong, states[3].OverrideBytes);
        Assert.Equal(10 * BytesInGigLong, states[3].EffectiveCapacityBytes);
        Assert.Equal(BytesInGigLong / (10.0 * BytesInGigLong), states[3].Rate);
    }

    [Fact]
    public async Task SetRealmCapacityOverride_ZeroValue_ClosesRealm()
    {
        using var scope = App.Services.CreateScope();

        await MaterializeEntitlements(scope);
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        var result = await manager.SetRealmCapacityOverride(3, 0);

        Assert.Equal(2, result.Code / 100);

        var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

        Assert.Equal(0, states[3].EffectiveCapacityBytes);
        Assert.Equal(-1, states[3].Rate);
        Assert.False(states[3].IsEligibleForAssignment);

        // the closed realm is never chosen; with per-realm demand (Docs/22 §2 —
        // bucket-0 spread gone) realm 4 carries no fixture demand and wins
        var realm = await manager.GetAvailableRealm();
        Assert.Equal(4, realm.Id);
    }

    [Fact]
    public async Task SetRealmCapacityOverride_NullValue_RestoresComputedCapacity()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        await manager.SetRealmCapacityOverride(3, 10 * BytesInGigLong);
        await manager.SetRealmCapacityOverride(3, null);

        var states = (await manager.GetRealmsCapacityState()).ToDictionary(s => s.RealmId);

        Assert.Null(states[3].OverrideBytes);
        Assert.Equal(states[3].ComputedCapacityBytes, states[3].EffectiveCapacityBytes);
    }

    [Fact]
    public async Task GetDataPlaneInfo_RestrictedUserManagerRealm_WithOvpnNas()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        var info = await manager.GetDataPlaneInfo(1);

        Assert.NotNull(info);
        Assert.Equal("usermanager", info.Kind);
        Assert.True(info.SupportsOvpnCert);
        Assert.True(info.SupportsPasswordChange);
        Assert.False(info.SupportsCredentialRotation);
        Assert.False(info.SupportsTrafficRefresh);
    }

    [Fact]
    public async Task GetDataPlaneInfo_OvpnBitWithoutImplementedOsType_NoCertSupport()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();

        server_moq
            .Setup(x => x.GetActiveNasInRealmOrAll(1))
            .ReturnsAsync([NewNas(11, 1, os_type: OperatingSystem.Ubuntu)]);

        var info = await manager.GetDataPlaneInfo(1);

        Assert.NotNull(info);
        Assert.False(info.SupportsOvpnCert);
    }

    [Fact]
    public async Task GetDataPlaneInfo_MixedRadiusKind_KindIsNull()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();

        server_moq
            .Setup(x => x.GetActiveRadiusInRealmOrAll(1))
            .ReturnsAsync(
            [
                NewRadius(11, 1, ServerFeature.UserManager),
                NewRadius(12, 1, ServerFeature.Xui),
            ]);

        var info = await manager.GetDataPlaneInfo(1);

        Assert.NotNull(info);
        Assert.Null(info.Kind);
    }

    [Fact]
    public async Task GetDataPlaneInfo_XuiKind_DisablesPasswordChange()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();

        server_moq
            .Setup(x => x.GetActiveRadiusInRealmOrAll(1))
            .ReturnsAsync([NewRadius(11, 1, ServerFeature.Xui)]);

        var info = await manager.GetDataPlaneInfo(1);

        Assert.NotNull(info);
        Assert.Equal("xui", info.Kind);
        Assert.False(info.SupportsPasswordChange);
        Assert.True(info.SupportsCredentialRotation);
        // Docs/43 D4: asked of the data plane, so it follows the x-ui server —
        // unlike the two flags above it is not derived from the kind
        Assert.True(info.SupportsTrafficRefresh);
    }

    [Fact]
    public async Task GetDataPlaneInfo_NoRadiusServer_DisablesPasswordChange()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        // realm 2 has only a NAS server (no radius bits) in the mock data
        var info = await manager.GetDataPlaneInfo(2);

        Assert.NotNull(info);
        Assert.Null(info.Kind);
        Assert.False(info.SupportsPasswordChange);
        Assert.True(info.SupportsOvpnCert);
        Assert.False(info.SupportsCredentialRotation);
    }

    [Fact]
    public async Task GetDataPlaneInfo_NullRealm_LegacyUserSeesEveryRealm()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();

        var info = await manager.GetDataPlaneInfo(null);

        Assert.NotNull(info);
        Assert.Equal("usermanager", info.Kind);
        // any realm with a Mikrotik OVPN NAS keeps the cert path for legacy users
        Assert.True(info.SupportsOvpnCert);
        Assert.True(info.SupportsPasswordChange);
        Assert.False(info.SupportsCredentialRotation);
    }

    [Fact]
    public async Task GetDataPlaneInfo_NullRealm_AnyXuiRadius_DisablesPasswordChange()
    {
        using var scope = App.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IServerManagementService>();
        var server_moq = scope.ServiceProvider.GetRequiredService<ServerRepositoryMoq>();

        server_moq
            .Setup(x => x.GetAllActiveRadius())
            .ReturnsAsync(
            [
                NewRadius(11, 1, ServerFeature.UserManager),
                NewRadius(50, 3, ServerFeature.Xui),
            ]);

        var info = await manager.GetDataPlaneInfo(null);

        Assert.NotNull(info);
        Assert.False(info.SupportsPasswordChange);
        Assert.True(info.SupportsCredentialRotation);
        Assert.True(info.SupportsTrafficRefresh);
    }

    private static void UsePlanStates(IServiceScope scope, params PlanStateEntity[] plans)
    {
        scope.ServiceProvider.GetRequiredService<PlanStateRepositoryMoq>()
            .Setup(repo => repo.GetAll())
            .ReturnsAsync([.. plans]);

        // Docs/50 phase 5: LoadActivePlans filters on the materialized
        // AccountEntitlement rows — seed what the hourly materializer would
        // write for these same view rows (the join mirror of the SQL). A
        // repeated UsePlanStates call replaces its own rows, never duplicates.
        var entitlement_moq = scope.ServiceProvider.GetRequiredService<AccountEntitlementRepositoryMoq>();

        foreach (var plan in plans)
        {
            entitlement_moq.Data.RemoveAll(row => row.Id == plan.Id);

            entitlement_moq.Data.Add(new AccountEntitlementEntity
            {
                Id = plan.Id,
                CurrentGrantId = plan.RenewalId ??
                    ((plan.ExpirationDate == null || plan.ExpirationDate > DateTime.Now) &&
                     (plan.TrafficLeft == null || plan.TrafficLeft > 0) ? 1 : null),
                EffectiveExpiry = plan.ExpirationDate,
                EffectiveTrafficLeft = plan.TrafficLeft,
            });
        }
    }

    /// <summary>
    /// Docs/50 phase 5: the default-fixture capacity reads need the materialized
    /// entitlement rows — JobInterval runs the materializer before the capacity
    /// check, so the tests do the same.
    /// </summary>
    private static Task MaterializeEntitlements(IServiceScope scope)
    {
        return scope.ServiceProvider.GetRequiredService<PhotonBypass.Application.Plan.IAccountEntitlementService>()
            .Run();
    }

    private static PlanStateEntity NewPlan(int realm_id, long? traffic_limit = null, short? days = null,
        int? rate_limit_meg = null, byte? users = 1, bool expired = false, long? traffic_left = null,
        bool inactive = false, string username = "User1", int id = 1)
    {
        return new PlanStateEntity
        {
            Id = id,
            Username = username,
            Status = inactive ? VpnAccountStatus.Deactivated : VpnAccountStatus.Active,
            SimultaneousUser = users,
            RealmId = realm_id,
            TrafficLimit = traffic_limit,
            TimeLimitInDays = days,
            RateLimitInMeg = rate_limit_meg,
            ExpirationDate = expired ? DateTime.Now.AddDays(-1) : DateTime.Now.AddDays(10),
            TrafficLeft = traffic_left,
        };
    }

    private static ServerEntity NewNas(int id, int realm_id, long capacity_bytes = 100,
        OperatingSystem os_type = OperatingSystem.Mikrotik)
    {
        return new ServerEntity
        {
            Id = id,
            IsActive = true,
            RealmId = realm_id,
            Name = $"Nas{id}",
            IpAddress = $"10.0.0.{id}",
            DomainName = $"nas{id}.photon-bypass.com",
            CapacityBytes = capacity_bytes,
            OsType = os_type,
            Features = ServerFeature.Ovpn,
        };
    }

    private static ServerEntity NewXuiNas(int id, int realm_id, int? max_clients, long capacity_bytes = 100)
    {
        return new ServerEntity
        {
            Id = id,
            IsActive = true,
            RealmId = realm_id,
            Name = $"Xui{id}",
            IpAddress = $"10.2.0.{id}",
            DomainName = $"xui{id}.photon-bypass.com",
            CapacityBytes = capacity_bytes,
            OsType = OperatingSystem.Ubuntu,
            Features = ServerFeature.Xui | ServerFeature.V2ray,
            MaxClients = max_clients,
        };
    }

    private static RealmEntity NewRealm(int id, string name, string? title)
    {
        return new RealmEntity
        {
            Id = id,
            IsActive = true,
            Name = name,
            Title = title,
        };
    }

    private static ServerEntity NewRadius(int id, int realm_id, ServerFeature radius_kind)
    {
        return new ServerEntity
        {
            Id = id,
            IsActive = true,
            RealmId = realm_id,
            Name = $"Radius{id}",
            IpAddress = $"10.1.0.{id}",
            DomainName = $"radius{id}.photon-bypass.com",
            CapacityBytes = 0,
            OsType = OperatingSystem.Mikrotik,
            Features = radius_kind,
        };
    }

    [GeneratedRegex(@"\((\d+(?:\.\d+)?)% from (\d+)\)")]
    private static partial Regex CapacityAlarmPattern();
}
