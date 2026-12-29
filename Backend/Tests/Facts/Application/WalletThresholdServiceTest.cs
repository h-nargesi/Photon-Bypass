using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using PhotonBypass.Application.Management;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;

namespace PhotonBypass.Test.Facts.Application;

public class WalletThresholdServiceTest : UnitLevelServiceInitializer
{
    private readonly Mock<IAccountRadiusSyncService> _accountRadiusMoq = new();

    protected override void AddClassTestServices(IHostApplicationBuilder builder)
    {
        builder.Services.AddTransient(_ => _accountRadiusMoq.Object);
        builder.Services.AddSingleton<TimeProvider>(new InstantTimeProvider());
    }

    [Fact]
    public async Task GrouplessUsers_AreOutsideTheSweep()
    {
        using var scope = App.Services.CreateScope();
        var history_moq = scope.ServiceProvider.GetRequiredService<HistoryRepositoryMoq>();

        var service = scope.ServiceProvider.GetRequiredService<IWalletThresholdService>();

        await service.CheckAndApply();

        Assert.Empty(history_moq.Data);
    }

    [Fact]
    public async Task Below_ThenAbove_AppliesAndReverts()
    {
        using var scope = App.Services.CreateScope();
        var wallet_repo = scope.ServiceProvider.GetRequiredService<IWalletRepository>();
        var history_moq = scope.ServiceProvider.GetRequiredService<HistoryRepositoryMoq>();

        UseGroupThreshold(scope.ServiceProvider, 0);

        var service = scope.ServiceProvider.GetRequiredService<IWalletThresholdService>();

        await service.CheckAndApply();

        var deactivated = history_moq.Data
            .Where(h => h.Title == IWalletThresholdService.HistoryTitle && h.Target == 3)
            .ToList();

        Assert.Single(deactivated);
        Assert.Equal("deactivated", deactivated[0].Value);

        await service.CheckAndApply();

        Assert.Single(history_moq.Data.Where(h => h.Target == 3));

        await wallet_repo.Save(new WalletEntity
        {
            UserId = 3,
            Amount = 1000,
            Direction = BalanceDirection.Credit,
            Status = BalanceStatus.Completed,
            Description = "charge",
        });

        await service.CheckAndApply();

        var states = history_moq.Data
            .Where(h => h.Title == IWalletThresholdService.HistoryTitle && h.Target == 3)
            .OrderBy(h => h.Id)
            .ToList();

        Assert.Equal(2, states.Count);
        Assert.Equal("activated", states[1].Value);

        await service.CheckAndApply();

        Assert.Equal(2, history_moq.Data.Count(h => h.Title == IWalletThresholdService.HistoryTitle && h.Target == 3));
    }

    [Fact]
    public async Task AboveThreshold_NoHistory()
    {
        using var scope = App.Services.CreateScope();
        var history_moq = scope.ServiceProvider.GetRequiredService<HistoryRepositoryMoq>();

        UseGroupThreshold(scope.ServiceProvider, -5000);

        var service = scope.ServiceProvider.GetRequiredService<IWalletThresholdService>();

        await service.CheckAndApply();

        Assert.Empty(history_moq.Data.Where(h => h.Title == IWalletThresholdService.HistoryTitle));
    }

    [Fact]
    public async Task SuspendedAccount_DeactivatePathIsSkipped()
    {
        using var scope = App.Services.CreateScope();
        var vpn_account_moq = scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>();
        var history_moq = scope.ServiceProvider.GetRequiredService<HistoryRepositoryMoq>();

        UseGroupThreshold(scope.ServiceProvider, 0);

        // management suspended User3's VPN: the below-threshold path leaves it
        // alone — the account is not a wallet-rule target anymore
        vpn_account_moq.Data.Single(account => account.Username == "User3").Status = VpnAccountStatus.Suspended;

        var service = scope.ServiceProvider.GetRequiredService<IWalletThresholdService>();

        await service.CheckAndApply();

        Assert.Empty(history_moq.Data.Where(history =>
            history.Title == IWalletThresholdService.HistoryTitle && history.Target == 3));
    }

    [Fact]
    public async Task SuspendedAccount_ActivatePathIsSkipped()
    {
        using var scope = App.Services.CreateScope();
        var vpn_account_moq = scope.ServiceProvider.GetRequiredService<VpnAccountRepositoryMoq>();
        var history_moq = scope.ServiceProvider.GetRequiredService<HistoryRepositoryMoq>();

        UseGroupThreshold(scope.ServiceProvider, -5000);

        vpn_account_moq.Data.Single(account => account.Username == "User3").Status = VpnAccountStatus.Suspended;

        // a previous run deactivated the config and the balance has recovered:
        // the recovery must not re-enable a manager-suspended VPN (D13)
        history_moq.Data.Add(new HistoryEntity
        {
            Target = 3,
            Title = IWalletThresholdService.HistoryTitle,
            Value = "deactivated",
        });

        var service = scope.ServiceProvider.GetRequiredService<IWalletThresholdService>();

        await service.CheckAndApply();

        Assert.Single(history_moq.Data.Where(h => h.Title == IWalletThresholdService.HistoryTitle));
    }

    [Fact]
    public async Task Evaluate_BelowThreshold_DeactivatesAndRecordsTransition()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        UseGroupThreshold(provider, 0);

        await provider.GetRequiredService<IWalletThresholdService>().Evaluate(3);

        _accountRadiusMoq.Verify(srv => srv.DeactivateUsers(IsUsernames("User3")), Times.Once);
        _accountRadiusMoq.Verify(srv => srv.ActivateUsers(It.IsAny<IEnumerable<string>>()), Times.Never);

        var row = Assert.Single(ThresholdHistory(provider));

        row.Target.Should().Be(3);
        row.Value.Should().Be("deactivated");
        row.Category.Should().Be(EventCategory.Transaction);
        row.Type.Should().Be(EventType.Information);
        row.VpnAccountId.Should().BeNull();
        row.Description.Should().Be("موجودی زیر آستانه؛ کانفیگ‌ها غیرفعال شد.");
    }

    [Fact]
    public async Task Evaluate_BelowThresholdAlreadyRecorded_EnforcesWithoutNewHistory()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        UseGroupThreshold(provider, 0);

        provider.GetRequiredService<HistoryRepositoryMoq>().Data.Add(new HistoryEntity
        {
            Target = 3,
            Title = IWalletThresholdService.HistoryTitle,
            Value = "deactivated",
        });

        await provider.GetRequiredService<IWalletThresholdService>().Evaluate(3);

        _accountRadiusMoq.Verify(srv => srv.DeactivateUsers(IsUsernames("User3")), Times.Once);

        Assert.Single(ThresholdHistory(provider));
    }

    [Fact]
    public async Task Evaluate_AboveThresholdAfterDeactivation_ActivatesAndRecords()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        UseGroupThreshold(provider, 0);

        provider.GetRequiredService<HistoryRepositoryMoq>().Data.Add(new HistoryEntity
        {
            Target = 3,
            Title = IWalletThresholdService.HistoryTitle,
            Value = "deactivated",
        });

        await provider.GetRequiredService<IWalletRepository>().Save(new WalletEntity
        {
            UserId = 3,
            Amount = 1000,
            Direction = BalanceDirection.Credit,
            Status = BalanceStatus.Completed,
            Description = "charge",
        });

        await provider.GetRequiredService<IWalletThresholdService>().Evaluate(3);

        _accountRadiusMoq.Verify(srv => srv.ActivateUsers(IsUsernames("User3")), Times.Once);
        _accountRadiusMoq.Verify(srv => srv.DeactivateUsers(It.IsAny<IEnumerable<string>>()), Times.Never);

        var states = ThresholdHistory(provider);

        states.Should().HaveCount(2);
        states[^1].Target.Should().Be(3);
        states[^1].Value.Should().Be("activated");
        states[^1].Description.Should().Be("موجودی بالای آستانه؛ کانفیگ‌ها فعال شد.");
    }

    [Fact]
    public async Task Evaluate_AboveThresholdNeverDeactivated_NoRadiusCallNoHistory()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        UseGroupThreshold(provider, 0);

        await provider.GetRequiredService<IWalletThresholdService>().Evaluate(2);

        _accountRadiusMoq.Verify(srv => srv.DeactivateUsers(It.IsAny<IEnumerable<string>>()), Times.Never);
        _accountRadiusMoq.Verify(srv => srv.ActivateUsers(It.IsAny<IEnumerable<string>>()), Times.Never);
        Assert.Empty(ThresholdHistory(provider));

        provider.GetRequiredService<VpnAccountRepositoryMoq>()
            .Verify(repo => repo.GetVisibleByUsers(It.IsAny<IEnumerable<int>>()), Times.Never);
    }

    [Fact]
    public async Task Evaluate_DeactivatedPanelUser_NoRadiusCallNoHistory()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        UseGroupThreshold(provider, 0);

        provider.GetRequiredService<PanelUserRepositoryMoq>().Data["User3"].Status = PanelUserStatus.Deactivated;

        // the sweep had switched the configs off, and the balance has recovered
        // while the panel user was deactivated
        provider.GetRequiredService<HistoryRepositoryMoq>().Data.Add(new HistoryEntity
        {
            Target = 3,
            Title = IWalletThresholdService.HistoryTitle,
            Value = "deactivated",
        });

        await provider.GetRequiredService<IWalletRepository>().Save(new WalletEntity
        {
            UserId = 3,
            Amount = 1000,
            Direction = BalanceDirection.Credit,
            Status = BalanceStatus.Completed,
            Description = "charge",
        });

        await provider.GetRequiredService<IWalletThresholdService>().Evaluate(3);

        // a credit must not switch the configs of a panel-deactivated user back
        // on: set-status does that when the panel user is reactivated (Docs/28 D4)
        _accountRadiusMoq.Verify(srv => srv.ActivateUsers(It.IsAny<IEnumerable<string>>()), Times.Never);
        _accountRadiusMoq.Verify(srv => srv.DeactivateUsers(It.IsAny<IEnumerable<string>>()), Times.Never);

        var row = Assert.Single(ThresholdHistory(provider));

        row.Value.Should().Be("deactivated");
    }

    [Fact]
    public async Task Evaluate_GrouplessUser_Noop()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;

        // Docs/56 D4: the threshold is mandatory — the only unruled user is
        // the groupless one (User3 stays outside every group here)
        provider.GetRequiredService<PanelUserRepositoryMoq>().Data.Values
            .Where(user => user.Username == "User3")
            .ToList()
            .ForEach(user => user.GroupId = null);

        await provider.GetRequiredService<IWalletThresholdService>().Evaluate(3);

        _accountRadiusMoq.Verify(srv => srv.DeactivateUsers(It.IsAny<IEnumerable<string>>()), Times.Never);
        Assert.Empty(ThresholdHistory(provider));

        provider.GetRequiredService<VpnAccountRepositoryMoq>()
            .Verify(repo => repo.GetVisibleByUsers(It.IsAny<IEnumerable<int>>()), Times.Never);
    }

    [Fact]
    public async Task Evaluate_OnlySuspendedAccounts_NoRadiusCall()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        UseGroupThreshold(provider, 0);

        provider.GetRequiredService<VpnAccountRepositoryMoq>()
            .Data.Single(account => account.Username == "User3").Status = VpnAccountStatus.Suspended;

        await provider.GetRequiredService<IWalletThresholdService>().Evaluate(3);

        _accountRadiusMoq.Verify(srv => srv.DeactivateUsers(It.IsAny<IEnumerable<string>>()), Times.Never);
        Assert.Empty(ThresholdHistory(provider));
    }

    [Fact]
    public async Task Evaluate_RadiusFailure_RetriesLogsAndWritesNoHistory()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        UseGroupThreshold(provider, 0);

        _accountRadiusMoq.Setup(srv => srv.DeactivateUsers(It.IsAny<IEnumerable<string>>()))
            .ThrowsAsync(new Exception("radius down"));

        await provider.GetRequiredService<IWalletThresholdService>().Evaluate(3);

        _accountRadiusMoq.Verify(srv => srv.DeactivateUsers(IsUsernames("User3")), Times.Exactly(3));
        Assert.Empty(ThresholdHistory(provider));

        _accountRadiusMoq.Setup(srv => srv.DeactivateUsers(It.IsAny<IEnumerable<string>>()))
            .Returns(Task.CompletedTask);
        _accountRadiusMoq.Invocations.Clear();

        await provider.GetRequiredService<IWalletThresholdService>().CheckAndApply();

        _accountRadiusMoq.Verify(srv => srv.DeactivateUsers(IsUsernames("User3")), Times.Once);

        var state = Assert.Single(ThresholdHistory(provider), h => h.Target == 3);

        state.Value.Should().Be("deactivated");
    }

    [Fact]
    public async Task CheckAndApply_RadiusFailureForOneUser_ContinuesWithTheOthers()
    {
        using var scope = App.Services.CreateScope();
        var provider = scope.ServiceProvider;
        UseGroupThreshold(provider, 0);

        var attempts = new List<string>();

        _accountRadiusMoq.Setup(srv => srv.DeactivateUsers(It.IsAny<IEnumerable<string>>()))
            .Returns<IEnumerable<string>>(names =>
            {
                attempts.AddRange(names);

                return names.Contains("User3")
                    ? Task.FromException(new Exception("radius down"))
                    : Task.CompletedTask;
            });

        await provider.GetRequiredService<IWalletThresholdService>().CheckAndApply();

        attempts.Count(username => username == "User3").Should().Be(3);
        attempts.Count(username => username == "User8").Should().Be(1);

        var states = ThresholdHistory(provider);

        states.Should().NotContain(h => h.Target == 3);
        states.Should().ContainSingle(h => h.Target == 8).Which.Value.Should().Be("deactivated");
    }

    private static void UseGroupThreshold(IServiceProvider provider, int threshold)
    {
        var groups = provider.GetRequiredService<UserGroupRepositoryMoq>();
        groups.Data[0].Threshold = threshold;

        foreach (var user in provider.GetRequiredService<PanelUserRepositoryMoq>().Data.Values)
        {
            user.GroupId = groups.Data[0].Id;
        }
    }

    private static IEnumerable<string> IsUsernames(params string[] expected) =>
        It.Is<IEnumerable<string>>(names => names.SequenceEqual(expected));

    private static List<HistoryEntity> ThresholdHistory(IServiceProvider provider) =>
        provider.GetRequiredService<HistoryRepositoryMoq>().Data
            .Where(h => h.Title == IWalletThresholdService.HistoryTitle)
            .ToList();

    private sealed class InstantTimeProvider : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new InstantTimer(callback, state);

            if (dueTime != Timeout.InfiniteTimeSpan)
            {
                _ = Task.Run(timer.Fire);
            }

            return timer;
        }

        private sealed class InstantTimer(TimerCallback callback, object? state) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;

            public void Dispose()
            {
            }

            public void Fire() => callback(state);
        }
    }
}
