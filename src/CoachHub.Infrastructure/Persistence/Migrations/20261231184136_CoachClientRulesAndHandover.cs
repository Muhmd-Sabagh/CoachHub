using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoachHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CoachClientRulesAndHandover : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ClientHandovers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CoachId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ToCoachId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FromCoachName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ToCoachName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ClientName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Message = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    OfferedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ClientAnsweredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClientHandovers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClientHandovers_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ClientHandovers_Coaches_CoachId",
                        column: x => x.CoachId,
                        principalTable: "Coaches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClientHandovers_Coaches_ToCoachId",
                        column: x => x.ToCoachId,
                        principalTable: "Coaches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CoachClientRules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CoachId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DurationPresetList = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    HasOwnOverdueSuspension = table.Column<bool>(type: "bit", nullable: false),
                    OverdueSuspensionDays = table.Column<int>(type: "int", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoachClientRules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoachClientRules_Coaches_CoachId",
                        column: x => x.CoachId,
                        principalTable: "Coaches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CoachAccessRules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CoachClientRulesId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Feature = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Access = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoachAccessRules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoachAccessRules_CoachClientRules_CoachClientRulesId",
                        column: x => x.CoachClientRulesId,
                        principalTable: "CoachClientRules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClientHandovers_ClientId",
                table: "ClientHandovers",
                column: "ClientId",
                unique: true,
                filter: "[ClosedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ClientHandovers_CoachId",
                table: "ClientHandovers",
                column: "CoachId");

            migrationBuilder.CreateIndex(
                name: "IX_ClientHandovers_ToCoachId",
                table: "ClientHandovers",
                column: "ToCoachId");

            migrationBuilder.CreateIndex(
                name: "IX_CoachAccessRules_CoachClientRulesId_Status_Feature",
                table: "CoachAccessRules",
                columns: new[] { "CoachClientRulesId", "Status", "Feature" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CoachClientRules_CoachId",
                table: "CoachClientRules",
                column: "CoachId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClientHandovers");

            migrationBuilder.DropTable(
                name: "CoachAccessRules");

            migrationBuilder.DropTable(
                name: "CoachClientRules");
        }
    }
}
