using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CoachHub.Infrastructure.Persistence;

/// <summary>
/// Whether the API can serve requests: the database answers and has every migration this build needs. Migrations are
/// never applied at start-up, so a deployment that skipped them would otherwise look healthy.
/// </summary>
public sealed class DatabaseReadiness(IServiceScopeFactory scopes, ILogger<DatabaseReadiness> logger)
{
    /// <summary>A probe must answer before the load balancer gives up on it.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    private readonly Lock _gate = new();
    private Task<bool>? _running;

    /// <summary>
    /// The driver does not stop at once when a server is down or frozen, so the check runs on its own and the probe stops
    /// waiting for it. Probes share the check that is running: a frozen server never collects more than one.
    /// </summary>
    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        Task<bool> check;
        lock (_gate)
        {
            if (_running is null or { IsCompleted: true }) _running = Task.Run(CheckAsync, CancellationToken.None);
            check = _running;
        }
        try
        {
            return await check.WaitAsync(Limit, cancellationToken);
        }
        catch (TimeoutException)
        {
            logger.LogError("The database did not answer the readiness check within {Seconds} seconds.", Limit.TotalSeconds);
            return false;
        }
    }

    private async Task<bool> CheckAsync()
    {
        try
        {
            using var limited = new CancellationTokenSource(Limit);
            await using var scope = scopes.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<CoachHubDbContext>().Database;
            if (!database.IsRelational()) return await database.CanConnectAsync(limited.Token);
            var pending = (await database.GetPendingMigrationsAsync(limited.Token)).ToArray();
            if (pending.Length == 0) return true;
            logger.LogError("The database is missing {Count} migrations, starting with {Migration}.", pending.Length, pending[0]);
            return false;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The database did not answer the readiness check.");
            return false;
        }
    }
}
