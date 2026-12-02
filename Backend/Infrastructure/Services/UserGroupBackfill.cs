using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using Serilog;

namespace PhotonBypass.Infra.Services;

/// <summary>
/// Idempotent startup sweep (Docs/28): every non-admin with an empty
/// <c>GroupId</c> joins the website group. It does not guess a group from
/// <c>Owner</c>. A failing database is logged and the host still starts.
/// </summary>
public sealed class UserGroupBackfill(IServiceScopeFactory scopeFactory) : IHostedService
{
    private readonly IServiceScopeFactory scope_factory = scopeFactory;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scope_factory.CreateScope();
            var groups = scope.ServiceProvider.GetRequiredService<IUserGroupRepository>();

            var website = await groups.GetByCode(UserGroupEntity.WebsiteCode);

            if (website == null)
            {
                website = new UserGroupEntity
                {
                    Code = UserGroupEntity.WebsiteCode,
                    Title = "وب سایت",
                };

                await groups.Save(website);
            }

            var assigned = await groups.AssignMissingNonAdmins(website.Id);

            if (assigned > 0)
            {
                Log.Information("User-group backfill assigned {Count} users to {Code}.", assigned, UserGroupEntity.WebsiteCode);
            }
        }
        catch (Exception error)
        {
            Log.Error(error, "User-group backfill failed; it will run again at the next start.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
