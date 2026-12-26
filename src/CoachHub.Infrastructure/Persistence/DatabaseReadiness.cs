using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CoachHub.Infrastructure.Persistence;

/// <summary>
/// Whether the API can serve requests: the database answers and has every migration this build needs. Migrations are
/// never applied at start-up, so a deployment that skipped them would otherwise look healthy.
/// </summary>
public sealed class DatabaseReadiness(CoachHubDbContext dbContext, ILogger<DatabaseReadiness> logger)
{
    /// <summary>A probe must answer before the load balancer gives up on it.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limited.CancelAfter(Limit);
        try
        {
            if (!dbContext.Database.IsRelational()) return await dbContext.Database.CanConnectAsync(limited.Token);
            var pending = (await dbContext.Database.GetPendingMigrationsAsync(limited.Token)).ToArray();
            if (pending.Length == 0) return true;
            logger.LogError("The database is missing {Count} migrations, starting with {Migration}.", pending.Length, pending[0]);
            return false;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "The database did not answer the readiness check.");
            return false;
        }
    }
}
