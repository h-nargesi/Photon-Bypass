using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PhotonBypass.Application.Account;
using PhotonBypass.Application.Authentication;
using PhotonBypass.Application.Basics;
using PhotonBypass.Application.Billing;
using PhotonBypass.Application.Connection;
using PhotonBypass.Application.Management;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Application.Outbox;
using PhotonBypass.Application.Plan;
using PhotonBypass.Application.Vpn;
using PhotonBypass.Domain.Management;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Tools;
using Quartz;
using Quartz.Simpl;

namespace PhotonBypass.Application;

public static class ServiceFactory
{
    public static void AddApplicationServices<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Services.BindValidateReturn<ManagementOptions>();

        builder.Services.AddLazyTransient<IAccountApplication, AccountApplication>();
        builder.Services.AddLazyTransient<IGroupThreshold, GroupThreshold>();
        builder.Services.AddLazyTransient<IUserGroupAssignment, UserGroupAssignment>();
        builder.Services.AddLazyTransient<IUserGroupApplication, UserGroupApplication>();
        builder.Services.AddLazyTransient<IPricingPlanApplication, PricingPlanApplication>();
        builder.Services.AddLazyTransient<IPlanPurchase, PlanPurchase>();
        builder.Services.AddLazyTransient<IUserManagementApplication, UserManagementApplication>();
        builder.Services.AddLazyTransient<ISelfServiceGuard, SelfServiceGuard>();
        builder.Services.AddLazyTransient<IAuthApplication, AuthApplication>();
        builder.Services.AddLazyTransient<IBasicsApplication, BasicsApplication>();
        builder.Services.AddLazyTransient<IConnectionApplication, ConnectionApplication>();
        builder.Services.AddLazyTransient<IPlanApplication, PlanApplication>();
        builder.Services.AddLazyTransient<IPlanUsageReader, PlanUsageReader>();
        // Docs/50 phase 4: the shadow AccountEntitlement materializer
        builder.Services.AddLazyTransient<IAccountEntitlementService, AccountEntitlementService>();
        // Docs/50 phase 7: grant transitions (stamped states, observed starts) and the next-grant notice (D13)
        builder.Services.AddLazyTransient<IGrantTransitionService, GrantTransitionService>();
        builder.Services.AddLazyTransient<IGrantNoticeService, GrantNoticeService>();
        // Docs/50 D8 (2026-12-26): the push rule — head, or first-auth once every grant ahead is applied
        builder.Services.AddLazyTransient<IGrantPushService, GrantPushService>();
        builder.Services.AddLazyTransient<IGrantHeadReader, GrantHeadReader>();
        builder.Services.AddLazyTransient<IGrantTransitionRunner, GrantTransitionRunner>();
        // Docs/39 D7: the hourly first-auth activation read-back
        builder.Services.AddLazyTransient<IFirstAuthActivationSync, FirstAuthActivationSync>();
        builder.Services.AddLazyTransient<IBillingApplication, BillingApplication>();
        builder.Services.AddLazyTransient<IWalletApplication, WalletApplication>();
        builder.Services.AddLazyTransient<IReceiptReviewApplication, ReceiptReviewApplication>();
        builder.Services.AddLazyTransient<IDebtCascadeService, DebtCascadeService>();
        builder.Services.AddLazySingleton<IAccountSettlementGate, AccountSettlementGate>();
        builder.Services.AddLazyTransient<IVpnApplication, VpnApplication>();
        builder.Services.AddLazyTransient<IServerManagementService, ServerManagementService>();
        builder.Services.AddLazyTransient<IServerCrudApplication, ServerCrudApplication>();
        builder.Services.AddLazyTransient<IRealmCrudApplication, RealmCrudApplication>();
        // Docs/25 D9: the admin connection test
        builder.Services.AddLazyTransient<IServerConnectionTester, ServerConnectionTester>();
        builder.Services.AddLazyTransient<IAccountMonitoringService, AccountMonitoringService>();
        // Docs/51 §4 / Docs/52 §6: the single financial-blocking evaluator
        // (the retired wallet-threshold radius rule and the cascade's account
        // moves both live here now)
        builder.Services.AddLazyScoped<IFinancialBlockingService, FinancialBlockingService>();
        // Docs/56 D9: the outbox worker core — its effect handlers land with
        // the phases that dispatch real server work (Phase 3 settlement)
        builder.Services.AddLazyTransient<IOutboxService, OutboxService>();

        builder.Services.AddQuartz(quartz =>
        {
            quartz.UseJobFactory<MicrosoftDependencyInjectionJobFactory>();

            var job_key = new JobKey("JobInterval");
            quartz.AddJob<JobInterval>(opts => opts.WithIdentity(job_key));

            quartz.AddTrigger(opts => opts
                .ForJob(job_key)
                .WithIdentity("JobInterval-trigger")
                .StartAt(JobInterval.FirstFireAt(DateTimeOffset.UtcNow))
                .WithSimpleSchedule(x => x
                    .WithIntervalInMinutes(JobInterval.IntervalInMinutes)
                    .RepeatForever()
                    .WithMisfireHandlingInstructionFireNow()
                )
            );

            // Docs/56 D9: the outbox poller — a five-second cadence so the
            // five-second retry spacing stays honest; producers still run the
            // first attempt right after their commit.
            var outbox_key = new JobKey("OutboxWorker");
            quartz.AddJob<OutboxWorker>(opts => opts.WithIdentity(outbox_key));

            quartz.AddTrigger(opts => opts
                .ForJob(outbox_key)
                .WithIdentity("OutboxWorker-trigger")
                .StartAt(OutboxWorker.FirstFireAt(DateTimeOffset.UtcNow))
                .WithSimpleSchedule(x => x
                    .WithIntervalInSeconds(OutboxWorker.IntervalSeconds)
                    .RepeatForever()
                    .WithMisfireHandlingInstructionFireNow()
                )
            );
        });

        builder.Services.AddQuartzHostedService(q => q.WaitForJobsToComplete = true);
    }
}
