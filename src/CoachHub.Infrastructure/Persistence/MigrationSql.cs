using Microsoft.EntityFrameworkCore.Migrations;

namespace CoachHub.Infrastructure.Persistence;

public static class MigrationSql
{
    /// <summary>
    /// Runs data SQL that touches a column or table which the same release adds. A deployment script puts each
    /// migration step in one batch, which SQL Server compiles before any of it runs, even when the migration is already
    /// applied; EXEC delays that to the moment the SQL runs. Use it for every data step in a migration.
    /// </summary>
    public static void DeferredSql(this MigrationBuilder migrationBuilder, string sql) =>
        migrationBuilder.Sql($"EXEC(N'{sql.Replace("'", "''", StringComparison.Ordinal)}');");
}
