using CoachHub.Application.Common.Exceptions;
using CoachHub.Domain.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CoachHub.Infrastructure.Persistence;

/// <summary>
/// Replacing a plan's content deletes rows with cascading keys. SQL Server then locks ranges next to them, which can belong
/// to other coaches' plans, so two such saves at once deadlock. Saves that delete content therefore take turns, for the
/// few milliseconds they need; saves that only add content run together, but not beside a deleting one.
/// </summary>
internal static class PlanContentLock
{
    private const int TimeoutMilliseconds = 15_000;

    /// <summary>
    /// Runs the save in one transaction that holds the lock of the plan kind until it commits: the caller's when there is
    /// one (an automatic step, P31), otherwise its own.
    /// </summary>
    public static async Task RunAsync(
        CoachHubDbContext dbContext, PlanKind kind, bool deletes, Func<Task> save, CancellationToken cancellationToken)
    {
        if (!dbContext.Database.IsRelational())
        {
            await save();
            return;
        }
        await using var transaction = dbContext.Database.CurrentTransaction is null
            ? await dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;
        var result = new SqlParameter("@result", System.Data.SqlDbType.Int) { Direction = System.Data.ParameterDirection.Output };
        await dbContext.Database.ExecuteSqlRawAsync(
            "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = @mode, @LockOwner = 'Transaction', @LockTimeout = @timeout",
            [result, new SqlParameter("@resource", $"PlanContent:{kind}"), new SqlParameter("@mode", deletes ? "Exclusive" : "Shared"),
                new SqlParameter("@timeout", TimeoutMilliseconds)], cancellationToken);
        if ((int)result.Value < 0) throw new ConflictException("The entry was changed at the same time. Reload and try again.");
        await save();
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
    }
}
