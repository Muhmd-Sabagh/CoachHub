using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CoachHub.Infrastructure.Persistence;

/// <summary>
/// One pass of a background worker, run by one process at a time. A host that recycles the API starts the new process
/// before the old one ends (IIS), so for a while two copies of every worker run. Each pass takes a SQL Server lock
/// named after its worker; a process that finds it taken skips the pass, because the other one is doing that work.
/// The lock has its own unpooled connection, so it ends with the pass, or with the process if that dies. It does not
/// cover a crash between sending a message and recording it: the outbox's leases and event keys still do.
/// </summary>
public static class WorkerPass
{
    /// <summary>Runs the pass in its own scope. False when another process holds the worker's lock.</summary>
    public static async Task<bool> RunAsync(
        IServiceScopeFactory scopes, string worker, ILogger logger,
        Func<IServiceProvider, CancellationToken, Task> pass, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<CoachHubDbContext>().Database;
        if (!database.IsSqlServer())
        {
            await pass(scope.ServiceProvider, cancellationToken);
            return true;
        }

        var connectionString = new SqlConnectionStringBuilder(database.GetConnectionString()) { Pooling = false };
        await using var connection = new SqlConnection(connectionString.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        if (!await TryLockAsync(connection, worker, cancellationToken))
        {
            logger.LogInformation("{Worker} skipped a pass: another process is running it.", worker);
            return false;
        }
        await pass(scope.ServiceProvider, cancellationToken);
        return true;
    }

    private static async Task<bool> TryLockAsync(SqlConnection connection, string worker, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            "DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', " +
            "@LockOwner = 'Session', @LockTimeout = 0; SELECT @result;";
        command.Parameters.AddWithValue("@resource", $"Worker:{worker}");
        // 0 or 1: granted; -1: another session holds it; anything lower is an error.
        var result = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
        return result >= 0 ? true : result == -1 ? false
            : throw new InvalidOperationException($"The lock of worker {worker} was not granted ({result}).");
    }
}
