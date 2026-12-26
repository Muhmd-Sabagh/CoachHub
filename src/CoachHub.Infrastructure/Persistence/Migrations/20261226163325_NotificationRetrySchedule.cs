using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoachHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NotificationRetrySchedule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NextAttemptAt",
                table: "Notifications",
                type: "datetimeoffset",
                nullable: true);

            // Messages of the last day that were waiting for a retry, or were stranded by a restart, are tried again.
            // Older ones stay as they are: their links have expired and their reminders are out of date.
            // EXEC: a deployment script runs this in the batch that adds the column, which would not compile otherwise.
            migrationBuilder.Sql("""
                EXEC(N'UPDATE [Notifications] SET [NextAttemptAt] = SYSDATETIMEOFFSET()
                WHERE [Status] IN (N''Failed'', N''Processing'') AND [ScheduledAt] > DATEADD(day, -1, SYSDATETIMEOFFSET());');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NextAttemptAt",
                table: "Notifications");
        }
    }
}
