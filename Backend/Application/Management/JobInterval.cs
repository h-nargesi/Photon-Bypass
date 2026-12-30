using Microsoft.Extensions.DependencyInjection;
using PhotonBypass.Application.Billing;
using PhotonBypass.Application.Plan;
using PhotonBypass.Domain;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Management;
using PhotonBypass.Domain.Plan;
using Quartz;
using Serilog;

namespace PhotonBypass.Application.Management;

[DisallowConcurrentExecution]
public class JobInterval(IServiceProvider service_provider) : IJob
{
    public const int IntervalInMinutes = 60;

    /// <summary>How long after process start the first hourly run waits.</summary>
    public const int StartDelayMinutes = 5;

    public static DateTimeOffset FirstFireAt(DateTimeOffset now) => now.AddMinutes(StartDelayMinutes);

    public async Task Execute(IJobExecutionContext context)
    {
        using var scope_main = service_provider.CreateScope();
        var server_mng_srv = scope_main.ServiceProvider.GetRequiredService<IServerManagementService>();

        try
        {
            await server_mng_srv.UpdateTrafficData();
        }
        catch (Exception error)
        {
            Log.Error(error, "UpdateTrafficData failed; the rest of JobInterval continues.");
        }

        // Docs/39 D13: correct first-auth renewals from the exact router
        // assignment or the earliest persisted traffic session.
        using (var scope_activation = service_provider.CreateScope())
        {
            var activation_sync = scope_activation.ServiceProvider.GetRequiredService<IFirstAuthActivationSync>();

            try
            {
                await activation_sync.Run();
            }
            catch (Exception error)
            {
                Log.Error(error, "FirstAuthActivationSync failed; the rest of JobInterval continues.");
            }
        }

        // Docs/50 phase 7 (D8/D13): stamp the grant transitions the timeline already
        // knows — a queued grant that reached the head, a grant that ended — before the
        // entitlement pass, so the materialized rows reflect them.
        using (var scope_transition = service_provider.CreateScope())
        {
            var transition_srv = scope_transition.ServiceProvider.GetRequiredService<IGrantTransitionService>();

            try
            {
                await transition_srv.Run();
            }
            catch (Exception error)
            {
                Log.Error(error, "GrantTransitionService failed; the rest of JobInterval continues.");
            }
        }

        // Docs/50 phase 4/5: the AccountEntitlement pass — the materialized timeline of
        // every account (divergences against the decision source logged). Since the read
        // switch the bulk readers — monitoring, capacity, the account list — read it.
        using (var scope_entitlement = service_provider.CreateScope())
        {
            var entitlement_srv = scope_entitlement.ServiceProvider.GetRequiredService<IAccountEntitlementService>();

            try
            {
                await entitlement_srv.Run();
            }
            catch (Exception error)
            {
                Log.Error(error, "AccountEntitlementService failed; the rest of JobInterval continues.");
            }
        }

        var plan_state_repo = scope_main.ServiceProvider.GetRequiredService<IPlanStateRepository>();

        var plan_state_list = await plan_state_repo.GetAll();

        if (plan_state_list.Count < 1)
        {
            await RunFinancialBlockingSweep(scope_main);
            return;
        }

        // The three parallel services must keep separate scopes: repositories are
        // scoped and share one SqlConnection per scope, so a shared scope would
        // make their parallel database calls collide on the same connection.
        using var scope_notif = service_provider.CreateScope();
        using var scope_abandoned = service_provider.CreateScope();
        using var scope_radius = service_provider.CreateScope();

        var account_mng_srv_1 = scope_notif.ServiceProvider.GetRequiredService<IAccountMonitoringService>();
        var account_mng_srv_2 = scope_abandoned.ServiceProvider.GetRequiredService<IAccountMonitoringService>();
        var account_radius_srv = scope_radius.ServiceProvider.GetRequiredService<IAccountRadiusSyncService>();

        // the monitoring services skip deactivated and debt-blocked accounts up
        // front (their Log.Fatal noise on missing accounts is pure noise
        // there); the radius sweep takes the full list and applies its own
        // Status filter
        var monitored_list = plan_state_list
            .Where(plan => plan.Status is not (VpnAccountStatus.Deactivated or VpnAccountStatus.Blocked))
            .ToList();

        try
        {
            await Task.WhenAll(
                account_mng_srv_1.NotifSendServices(monitored_list),
                account_radius_srv.DeactivateInvalidRadiusUsers(plan_state_list),
                account_mng_srv_2.InactiveAbandonedUsers(monitored_list),
                server_mng_srv.CheckUserServerBalance());
        }
        catch (Exception error)
        {
            Log.Error(error, "A parallel JobInterval branch failed; the rest of JobInterval continues.");
        }

        await RunFinancialBlockingSweep(scope_main);
    }

    private static async Task RunFinancialBlockingSweep(IServiceScope scope_main)
    {
        // The periodic financial-blocking sweep (Docs/51 §4, Docs/52 §6): one
        // batched read of every payer's balance, effective floor and
        // outstanding rejections, then the Blocked/Active transitions. A
        // threshold change applies here, never on edit.
        var blocking_srv = scope_main.ServiceProvider
            .GetRequiredService<IFinancialBlockingService>();

        var result = await blocking_srv.Sweep();

        await blocking_srv.ApplyAfterCommit(result, scope_main.ServiceProvider.GetRequiredService<IJobContext>().Username);
    }

}