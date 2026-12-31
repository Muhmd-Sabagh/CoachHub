using CoachHub.Application.Clients;
using CoachHub.Domain.Billing;
using CoachHub.Domain.Clients;
using CoachHub.Domain.Settings;
using CoachHub.Infrastructure.Billing;
using CoachHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoachHub.Infrastructure.Clients;

/// <summary>The scheduled subscription pass (P22). The worker runs as system work, so the tenant filters do not narrow it.</summary>
public sealed class SubscriptionScheduleRepository(CoachHubDbContext dbContext) : ISubscriptionScheduleRepository
{
    public async Task<OverdueSuspensionRules> OverdueSuspensionRulesAsync(CancellationToken cancellationToken) => new(
        await dbContext.Set<PlatformSettings>().Select(x => x.OverdueSuspensionDays).FirstOrDefaultAsync(cancellationToken),
        await dbContext.Set<CoachClientRules>().Where(x => x.HasOwnOverdueSuspension)
            .ToDictionaryAsync(x => x.CoachId, x => x.OverdueSuspensionDays, cancellationToken));

    public async Task<IReadOnlyList<Subscription>> ListResumeDueAsync(DateOnly today, CancellationToken cancellationToken) =>
        await dbContext.Set<Subscription>()
            .Where(x => x.SuspendedAt != null && x.ResumesOn != null && x.ResumesOn <= today)
            .ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyList<Subscription>> ListWithOverdueInvoicesAsync(
        DateTimeOffset dueBy, IReadOnlyCollection<Guid> coaches, bool others, CancellationToken cancellationToken)
    {
        var overdue = dbContext.Set<Invoice>()
            .Overdue(dueBy).Where(invoice => invoice.SubscriptionId != null)
            .Select(invoice => invoice.SubscriptionId!.Value);
        return await dbContext.Set<Subscription>().Where(x => overdue.Contains(x.Id) && coaches.Contains(x.CoachId) != others)
            .ToArrayAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Subscription>> ListSuspendedForOverdueAsync(CancellationToken cancellationToken) =>
        await dbContext.Set<Subscription>().Where(x => x.SuspendedForOverdueInvoice).ToArrayAsync(cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => dbContext.SaveChangesAsync(cancellationToken);
}

/// <summary>Runs the scheduled subscription pass every hour (P22). One process at a time (<see cref="WorkerPass"/>).</summary>
public sealed class SubscriptionScheduleWorker(IServiceScopeFactory scopes, ILogger<SubscriptionScheduleWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await WorkerPass.RunAsync(scopes, nameof(SubscriptionScheduleWorker), logger,
                    (services, token) => services.GetRequiredService<SubscriptionScheduleService>().RunAsync(token), stoppingToken);
            }
            // A timeout inside the pass also surfaces as a cancellation; letting it out would stop the whole API.
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { logger.LogError(ex, "Scheduled subscription pass failed."); }
            await timer.WaitForNextTickAsync(stoppingToken);
        }
    }
}
