using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoachHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PlanActivation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AssignedAt",
                table: "WorkoutPlans",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ActivatedAt",
                table: "WorkoutPlanRevisions",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AssignedAt",
                table: "DietPlans",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ActivatedAt",
                table: "DietPlanRevisions",
                type: "datetimeoffset",
                nullable: true);

            // Plans from before: every version that isn't a draft counts from its creation. Whether an archived version was a
            // draft is unknown; it is taken as active, so that no client loses the history of a plan they followed.
            foreach (var plan in new[] { "Diet", "Workout" })
            {
                migrationBuilder.DeferredSql($"UPDATE [{plan}Plans] SET [AssignedAt] = [CreatedAt] WHERE [ClientId] IS NOT NULL;");
                migrationBuilder.DeferredSql($"UPDATE [{plan}PlanRevisions] SET [ActivatedAt] = [CreatedAt] WHERE [Status] <> N'Draft';");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AssignedAt",
                table: "WorkoutPlans");

            migrationBuilder.DropColumn(
                name: "ActivatedAt",
                table: "WorkoutPlanRevisions");

            migrationBuilder.DropColumn(
                name: "AssignedAt",
                table: "DietPlans");

            migrationBuilder.DropColumn(
                name: "ActivatedAt",
                table: "DietPlanRevisions");
        }
    }
}
