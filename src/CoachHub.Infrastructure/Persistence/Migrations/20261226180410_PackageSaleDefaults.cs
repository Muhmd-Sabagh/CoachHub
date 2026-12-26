using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoachHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PackageSaleDefaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DefaultCurrencyId",
                table: "Packages",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DefaultDurationMonths",
                table: "Packages",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DefaultPrice",
                table: "Packages",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Packages_DefaultCurrencyId",
                table: "Packages",
                column: "DefaultCurrencyId");

            migrationBuilder.AddForeignKey(
                name: "FK_Packages_Currencies_DefaultCurrencyId",
                table: "Packages",
                column: "DefaultCurrencyId",
                principalTable: "Currencies",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Packages_Currencies_DefaultCurrencyId",
                table: "Packages");

            migrationBuilder.DropIndex(
                name: "IX_Packages_DefaultCurrencyId",
                table: "Packages");

            migrationBuilder.DropColumn(
                name: "DefaultCurrencyId",
                table: "Packages");

            migrationBuilder.DropColumn(
                name: "DefaultDurationMonths",
                table: "Packages");

            migrationBuilder.DropColumn(
                name: "DefaultPrice",
                table: "Packages");
        }
    }
}
