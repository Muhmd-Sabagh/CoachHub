using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoachHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CoachPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CoachPayments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CoachId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlanNameEn = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    PlanNameAr = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PaidOn = table.Column<DateOnly>(type: "date", nullable: false),
                    PeriodStart = table.Column<DateOnly>(type: "date", nullable: true),
                    PeriodEnd = table.Column<DateOnly>(type: "date", nullable: true),
                    Reference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    RecordedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PreviousEndsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    WasTrial = table.Column<bool>(type: "bit", nullable: false),
                    VoidedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    VoidReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoachPayments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoachPayments_Coaches_CoachId",
                        column: x => x.CoachId,
                        principalTable: "Coaches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CoachPayments_Currencies_CurrencyId",
                        column: x => x.CurrencyId,
                        principalTable: "Currencies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PlatformPlans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NameEn = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Price = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BillingMonths = table.Column<int>(type: "int", nullable: false),
                    MaxActiveClients = table.Column<int>(type: "int", nullable: true),
                    StorageGigabytes = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformPlans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlatformPlans_Currencies_CurrencyId",
                        column: x => x.CurrencyId,
                        principalTable: "Currencies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CoachSubscriptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CoachId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlanNameEn = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    PlanNameAr = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Price = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CurrencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BillingMonths = table.Column<int>(type: "int", nullable: false),
                    MaxActiveClients = table.Column<int>(type: "int", nullable: true),
                    StorageGigabytes = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: true),
                    IsTrial = table.Column<bool>(type: "bit", nullable: false),
                    StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    EndsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoachSubscriptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoachSubscriptions_Coaches_CoachId",
                        column: x => x.CoachId,
                        principalTable: "Coaches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CoachSubscriptions_Currencies_CurrencyId",
                        column: x => x.CurrencyId,
                        principalTable: "Currencies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CoachSubscriptions_PlatformPlans_PlanId",
                        column: x => x.PlanId,
                        principalTable: "PlatformPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CoachPayments_CoachId_PaidOn",
                table: "CoachPayments",
                columns: new[] { "CoachId", "PaidOn" });

            migrationBuilder.CreateIndex(
                name: "IX_CoachPayments_CurrencyId",
                table: "CoachPayments",
                column: "CurrencyId");

            migrationBuilder.CreateIndex(
                name: "IX_CoachPayments_PaidOn",
                table: "CoachPayments",
                column: "PaidOn");

            migrationBuilder.CreateIndex(
                name: "IX_CoachSubscriptions_CoachId",
                table: "CoachSubscriptions",
                column: "CoachId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CoachSubscriptions_CurrencyId",
                table: "CoachSubscriptions",
                column: "CurrencyId");

            migrationBuilder.CreateIndex(
                name: "IX_CoachSubscriptions_EndsOn",
                table: "CoachSubscriptions",
                column: "EndsOn");

            migrationBuilder.CreateIndex(
                name: "IX_CoachSubscriptions_PlanId",
                table: "CoachSubscriptions",
                column: "PlanId");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformPlans_CurrencyId",
                table: "PlatformPlans",
                column: "CurrencyId");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformPlans_NameEn",
                table: "PlatformPlans",
                column: "NameEn",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CoachPayments");

            migrationBuilder.DropTable(
                name: "CoachSubscriptions");

            migrationBuilder.DropTable(
                name: "PlatformPlans");
        }
    }
}
