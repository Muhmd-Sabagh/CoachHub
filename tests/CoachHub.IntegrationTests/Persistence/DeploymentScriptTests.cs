using System.Text.RegularExpressions;
using CoachHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CoachHub.IntegrationTests.Persistence;

/// <summary>
/// Releases apply the idempotent script, not <c>MigrateAsync</c>, and the script puts each migration step in one batch.
/// It must run on an empty database and on one that holds data, and again without doing anything.
/// </summary>
public sealed partial class DeploymentScriptTests : IAsyncLifetime
{
    /// <summary>The last migration before the 2026-12-26 release (billing races and notification retries).</summary>
    private const string Previous = "20261123112208_CheckInListIndex";
    private readonly SqlServerTestDatabase _database = new();

    public async Task InitializeAsync()
    {
        await using var context = _database.CreateContext();
        await context.GetService<Microsoft.EntityFrameworkCore.Storage.IRelationalDatabaseCreator>().CreateAsync();
    }

    public Task DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task The_script_builds_an_empty_database_and_can_run_again()
    {
        await using var context = _database.CreateContext();
        await RunScriptAsync(context);
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        await RunScriptAsync(context);
        Assert.Equal(context.Database.GetMigrations(), await context.Database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task The_script_upgrades_a_database_with_invoices_and_failed_notifications()
    {
        await using var context = _database.CreateContext();
        await RunScriptAsync(context, Previous);
        await context.Database.ExecuteSqlRawAsync(Data);

        await RunScriptAsync(context);
        var once = await StateAsync(context);
        await RunScriptAsync(context);

        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.Equal(once, await StateAsync(context));
        Assert.Equal(["failed last week: leave", "failed today: retry", "pending: leave", "processing today: retry", "sent: leave"],
            once.Where(row => !row.StartsWith("INV", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        // The amounts are untouched and every invoice has the version that guards its payments.
        Assert.Equal(["INV-1: 100.00 40.00 PartiallyPaid versioned", "INV-2: 250.50 0.00 Issued versioned"],
            once.Where(row => row.StartsWith("INV", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    private static async Task RunScriptAsync(CoachHubDbContext context, string? to = null)
    {
        var script = context.GetService<IMigrator>().GenerateScript(null, to, MigrationsSqlGenerationOptions.Idempotent);
        foreach (var batch in Batches().Split(script).Where(batch => !string.IsNullOrWhiteSpace(batch)))
        {
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = batch;
            await context.Database.OpenConnectionAsync();
            await command.ExecuteNonQueryAsync();
        }
    }

    private static async Task<string[]> StateAsync(CoachHubDbContext context) => await context.Database.SqlQueryRaw<string>("""
        SELECT CONCAT([Subject], CASE WHEN [NextAttemptAt] IS NULL THEN N': leave' ELSE N': retry' END) AS [Value] FROM [Notifications]
        UNION ALL
        SELECT CONCAT([Number], N': ', [Total], N' ', [Paid], N' ', [Status], CASE WHEN [RowVersion] IS NULL THEN N'' ELSE N' versioned' END) FROM [Invoices]
        """).ToArrayAsync();

    private const string Data = """
        DECLARE @coach uniqueidentifier = NEWID(), @client uniqueidentifier = NEWID(), @currency uniqueidentifier = NEWID(), @now datetimeoffset = SYSDATETIMEOFFSET();
        INSERT INTO [Coaches] ([Id], [DisplayName], [IsActive], [CreatedAt]) VALUES (@coach, N'Coach', 1, @now);
        INSERT INTO [Clients] ([Id], [CoachId], [Name], [JoinDate], [IsActive]) VALUES (@client, @coach, N'Client', @now, 1);
        INSERT INTO [Currencies] ([Id], [Code], [Name], [IsActive]) VALUES (@currency, N'EGP', N'Egyptian pound', 1);
        INSERT INTO [Invoices] ([Id], [CoachId], [ClientId], [Number], [CurrencyId], [Total], [Paid], [Status], [IssuedAt]) VALUES
            (NEWID(), @coach, @client, N'INV-1', @currency, 100, 40, N'PartiallyPaid', @now),
            (NEWID(), @coach, @client, N'INV-2', @currency, 250.5, 0, N'Issued', @now);
        INSERT INTO [Notifications] ([Id], [Channel], [Recipient], [Subject], [Body], [ScheduledAt], [Status], [AttemptCount]) VALUES
            (NEWID(), N'Email', N'a@coachhub.test', N'failed today', N'x', DATEADD(hour, -2, @now), N'Failed', 1),
            (NEWID(), N'Email', N'a@coachhub.test', N'processing today', N'x', DATEADD(hour, -2, @now), N'Processing', 1),
            (NEWID(), N'Email', N'a@coachhub.test', N'failed last week', N'x', DATEADD(day, -7, @now), N'Failed', 1),
            (NEWID(), N'Email', N'a@coachhub.test', N'pending', N'x', @now, N'Pending', 0),
            (NEWID(), N'Email', N'a@coachhub.test', N'sent', N'x', @now, N'Sent', 1);
        """;

    [GeneratedRegex(@"^GO\s*$", RegexOptions.Multiline)]
    private static partial Regex Batches();
}
