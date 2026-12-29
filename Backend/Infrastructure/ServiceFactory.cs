using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Outbox;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Servers;
using PhotonBypass.Domain.Static;
using PhotonBypass.Infra.Database;
using PhotonBypass.Infra.Repository;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Infra.Services;
using PhotonBypass.Tools;

namespace PhotonBypass.Infra;

public static class ServiceFactory
{
    public static void AddInfrastructureServices<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddSingleton<IEntityEventService, EntityEventService>();
        builder.Services.BindValidateReturn<LocalDapperOptions>("LocalDatabaseOptions");
        builder.Services.AddMemoryCache();
        builder.Services.AddScoped<LocalDbContext>();

        // Docs/20 D7–D12: the server configurations live as files outside the web root
        builder.Services.BindValidateReturn<ServerConfigOptions>("ServerConfigOptions");
        builder.Services.AddLazySingleton<IServerConfigStore, ServerConfigFileStore>();
        builder.Services.AddSingleton<LegacyServerConfigMigration>();
        builder.Services.AddHostedService(provider => provider.GetRequiredService<LegacyServerConfigMigration>());

        // legacy reads only (D11): the startup migration of the Server.Config column and nothing else
        builder.Services.WireServerConfigProtection();

        builder.Services.AddLazyTransient<IPanelUserRepository, PanelUserRepository>();
        builder.Services.AddLazyTransient<IUserGroupRepository, UserGroupRepository>();
        builder.Services.AddSingleton<UserGroupBackfill>();
        builder.Services.AddHostedService(provider => provider.GetRequiredService<UserGroupBackfill>());
        builder.Services.AddLazyTransient<IVpnAccountRepository, VpnAccountRepository>();
        builder.Services.AddLazyTransient<IHistoryRepository, HistoryRepository>();
        builder.Services.AddLazyTransient<IResetPassRepository, ResetPassRepository>();
        builder.Services.AddLazyTransient<ITelegramLinkRepository, TelegramLinkRepository>();
        builder.Services.AddLazyTransient<IRenewalRepository, RenewalRepository>();
        builder.Services.AddLazyTransient<ITrafficDataRepository, TrafficDataRepository>();
        // Docs/50 phase 4: the materialized sequential-timeline read model (shadow)
        builder.Services.AddLazyTransient<IAccountEntitlementRepository, AccountEntitlementRepository>();
        // Docs/50 phase 6: the x-ui counter anchor moved from Renewal to the data-plane binding
        builder.Services.AddLazyTransient<IDataPlaneBindingRepository, DataPlaneBindingRepository>();
        builder.Services.AddLazyTransient<IServerRepository, ServerRepository>();
        builder.Services.AddLazyTransient<IPlanStateRepository, PlanStateRepository>();
        builder.Services.AddLazyTransient<IRealmRepository, RealmRepository>();
        builder.Services.AddLazyTransient<IPriceRepository, PriceRepository>();
        builder.Services.AddLazyTransient<IPricingPlanRepository, PricingPlanRepository>();
        builder.Services.AddLazyTransient<IWalletRepository, WalletRepository>();
        builder.Services.AddLazyTransient<IInvoiceRepository, InvoiceRepository>();
        // Docs/56 D6: transactional-outbox storage (server application work)
        builder.Services.AddLazyTransient<IOutboxRepository, OutboxRepository>();
        builder.Services.AddLazyTransient<IAccountRadiusSyncService, AccountRadiusSyncService>();
        builder.Services.AddLazyTransient<ISessionRadiusSyncService, SessionRadiusSyncService>();

        builder.Services.AddLazySingleton<IPriceCalculator, PriceCalculator>();
        builder.Services.AddSingleton<PlanCalculatorWarmup>();
        builder.Services.AddHostedService(provider => provider.GetRequiredService<PlanCalculatorWarmup>());
        builder.Services.AddSingleton<PricePool>();
    }
}