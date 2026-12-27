using CoachHub.Application.Communications;
using CoachHub.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoachHub.Infrastructure.Communications;

public sealed class NotificationDispatcher(IServiceScopeFactory scopes, ILogger<NotificationDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await WorkerPass.RunAsync(scopes, nameof(NotificationDispatcher), logger,
                    (services, token) => services.GetRequiredService<NotificationService>().DispatchDueAsync(token), stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { logger.LogError(ex, "Notification dispatch cycle failed."); }
            await timer.WaitForNextTickAsync(stoppingToken);
        }
    }
}
