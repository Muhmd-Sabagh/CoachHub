using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoachHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InvoiceBilledPeriod : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BilledPeriod",
                table: "Invoices",
                type: "int",
                nullable: true);

            // Older invoices name their period only where there is no doubt; the others stay empty. The original sale is
            // the only period there was when a subscription's one invoice before its first renewal was issued. After each
            // renewal, one invoice for exactly the renewal's price and currency bills that renewal, as long as
            // every period before it had its one invoice too.
            migrationBuilder.DeferredSql("""
                WITH [Counted] AS (
                    SELECT i.[Id], i.[SubscriptionId], i.[Total], i.[CurrencyId],
                        (SELECT COUNT(*) FROM [SubscriptionRenewals] r WHERE r.[SubscriptionId] = i.[SubscriptionId] AND r.[RecordedAt] <= i.[IssuedAt]) AS [Renewals]
                    FROM [Invoices] i
                    WHERE i.[SubscriptionId] IS NOT NULL AND i.[Status] NOT IN ('Voided', 'Draft')
                ), [Grouped] AS (
                    SELECT *, COUNT(*) OVER (PARTITION BY [SubscriptionId], [Renewals]) AS [Together],
                        ROW_NUMBER() OVER (PARTITION BY [SubscriptionId] ORDER BY [Renewals], [Id]) - 1 AS [Position]
                    FROM [Counted]
                ), [Matched] AS (
                    SELECT g.[Id], g.[SubscriptionId], g.[Renewals], COALESCE(n.[SequenceNumber], 0) AS [Period],
                        CASE WHEN g.[Together] = 1 AND g.[Position] = g.[Renewals]
                            AND (g.[Renewals] = 0 OR (n.[Price] = g.[Total] AND n.[CurrencyId] = g.[CurrencyId])) THEN 0 ELSE 1 END AS [Doubt]
                    FROM [Grouped] g
                    OUTER APPLY (
                        SELECT r.[SequenceNumber], r.[Price], r.[CurrencyId] FROM [SubscriptionRenewals] r
                        WHERE r.[SubscriptionId] = g.[SubscriptionId] AND g.[Renewals] > 0
                        ORDER BY r.[SequenceNumber] OFFSET CASE WHEN g.[Renewals] > 0 THEN g.[Renewals] - 1 ELSE 0 END ROWS FETCH NEXT 1 ROWS ONLY
                    ) n
                ), [Certain] AS (
                    SELECT *, SUM([Doubt]) OVER (PARTITION BY [SubscriptionId] ORDER BY [Renewals] RANGE UNBOUNDED PRECEDING) AS [Doubts]
                    FROM [Matched]
                )
                UPDATE i SET [BilledPeriod] = c.[Period]
                FROM [Invoices] i JOIN [Certain] c ON c.[Id] = i.[Id]
                WHERE c.[Doubts] = 0;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_SubscriptionId_BilledPeriod",
                table: "Invoices",
                columns: new[] { "SubscriptionId", "BilledPeriod" },
                unique: true,
                filter: "[SubscriptionId] IS NOT NULL AND [BilledPeriod] IS NOT NULL AND [Status] <> N'Voided'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Invoices_SubscriptionId_BilledPeriod",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "BilledPeriod",
                table: "Invoices");
        }
    }
}
