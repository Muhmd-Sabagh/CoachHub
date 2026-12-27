using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoachHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ClientAttention : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "EndingSoonDays",
                table: "CoachSettings",
                type: "int",
                nullable: false,
                defaultValue: 7);

            migrationBuilder.AddColumn<int>(
                name: "QuietDays",
                table: "CoachSettings",
                type: "int",
                nullable: false,
                defaultValue: 5);

            migrationBuilder.CreateIndex(
                name: "IX_FoodLogEntries_ClientId_UpdatedAt",
                table: "FoodLogEntries",
                columns: new[] { "ClientId", "UpdatedAt" })
                .Annotation("SqlServer:Include", new[] { "CoachId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FoodLogEntries_ClientId_UpdatedAt",
                table: "FoodLogEntries");

            migrationBuilder.DropColumn(
                name: "EndingSoonDays",
                table: "CoachSettings");

            migrationBuilder.DropColumn(
                name: "QuietDays",
                table: "CoachSettings");
        }
    }
}
