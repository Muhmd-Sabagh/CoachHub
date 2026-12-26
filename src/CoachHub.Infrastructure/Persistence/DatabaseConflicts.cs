using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CoachHub.Infrastructure.Persistence;

public static class DatabaseConflicts
{
    /// <summary>
    /// Two requests changed the same thing at once: a stale row, a unique value taken in the meantime, or a deadlock.
    /// Trying again helps, so it is a conflict and not a server error.
    /// </summary>
    public static bool IsConflict(Exception exception) => exception is DbUpdateConcurrencyException ||
        exception.GetBaseException() is SqlException { Number: 1205 or 2601 or 2627 };
}
