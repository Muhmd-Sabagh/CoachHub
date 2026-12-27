using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoachHub.Infrastructure.Persistence.Migrations
{
    /// <summary>Lets accounts be created at the same moment. No table changes.</summary>
    public partial class SimultaneousAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The roles exist from the start; the first accounts used to create them, and two at once refused each other.
            migrationBuilder.DeferredSql("""
                INSERT INTO [Roles] ([Id], [Name], [NormalizedName], [ConcurrencyStamp])
                SELECT NEWID(), r.[Name], UPPER(r.[Name]), CONVERT(nvarchar(36), NEWID())
                FROM (VALUES (N'Administrator'), (N'Coach'), (N'Client')) r ([Name])
                WHERE NOT EXISTS (SELECT 1 FROM [Roles] x WHERE x.[NormalizedName] = UPPER(r.[Name]));
                """);

            // Readers don't wait for writers. EF Core sets this on databases it creates, so the application is developed and
            // tested with it; a database created by hand lacks it, and requests that save accounts then deadlock.
            // ROLLBACK IMMEDIATE ends other connections, which would keep the change waiting.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM sys.databases WHERE [database_id] = DB_ID() AND [is_read_committed_snapshot_on] = 0)
                    EXEC(N'ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;');
                """, suppressTransaction: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The roles and the setting stay: earlier versions work with both.
        }
    }
}
