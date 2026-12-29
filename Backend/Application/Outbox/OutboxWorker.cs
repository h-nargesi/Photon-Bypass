using Microsoft.Extensions.DependencyInjection;
using Quartz;

namespace PhotonBypass.Application.Outbox;

/// <summary>
/// The outbox poller (Docs/56 D9): claims and applies due server work every
/// few seconds. The first attempt of freshly dispatched work does not wait
/// for this job — the producer calls <see cref="IOutboxService.RunDueAsync"/>
/// right after its commit; the job is the safety net for retries, reclaimed
/// leases and items whose producer never ran the first attempt.
/// </summary>
[DisallowConcurrentExecution]
public class OutboxWorker(IServiceProvider service_provider) : IJob
{
    public const int IntervalSeconds = 5;

    /// <summary>How long after process start the first poll waits — the host finishes starting first.</summary>
    public const int StartDelaySeconds = 5;

    public static DateTimeOffset FirstFireAt(DateTimeOffset now) => now.AddSeconds(StartDelaySeconds);

    public async Task Execute(IJobExecutionContext context)
    {
        using var scope = service_provider.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IOutboxService>();

        await service.RunDueAsync(context.CancellationToken);
    }
}
