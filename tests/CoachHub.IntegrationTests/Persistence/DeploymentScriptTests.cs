using System.Globalization;
using System.Text;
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
        // As in a database created by hand.
        await context.Database.ExecuteSqlRawAsync("ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT OFF WITH ROLLBACK IMMEDIATE");
        await RunScriptAsync(context);
        Assert.True(await context.Database.SqlQueryRaw<bool>(
            "SELECT [is_read_committed_snapshot_on] AS [Value] FROM sys.databases WHERE [database_id] = DB_ID()").SingleAsync());
        Assert.Equal(3, await context.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM [Roles]").SingleAsync());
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
        // P24: a coach's saved settings start with the default days.
        Assert.Equal(["7 5"], await context.Database.SqlQueryRaw<string>("SELECT CONCAT([EndingSoonDays], N' ', [QuietDays]) AS [Value] FROM [CoachSettings]").ToArrayAsync());
    }

    /// <summary>
    /// Invoices from before periods were recorded. Each subscription is named after its case: s = sale, r = renewal,
    /// i = invoice, in the order they happened (v = voided invoice, d = invoice for 150, less than a renewal's price and more than the sale's, p = invoice for
    /// twice the sale's price).
    /// </summary>
    [Fact]
    public async Task The_script_names_the_billed_period_only_where_it_is_certain()
    {
        await using var context = _database.CreateContext();
        await RunScriptAsync(context, "20261226171608_DataProtectionKeys");
        await context.Database.ExecuteSqlRawAsync(Data);
        string[] cases = ["si", "sir", "siri", "siriri", "sri", "sii", "sird", "sirii", "svi", "siir", "sp", "spr", "sd", "sdr", "sdri"];
        foreach (var (index, steps) in cases.Index()) await context.Database.ExecuteSqlRawAsync(SubscriptionData(index, steps));

        await RunScriptAsync(context);
        await RunScriptAsync(context);

        var periods = await context.Database.SqlQueryRaw<string>("""
            SELECT CONCAT(LEFT([Number], CHARINDEX('/', [Number]) - 1), ':', STRING_AGG(COALESCE(CAST([BilledPeriod] AS nvarchar(5)), '-'), ',') WITHIN GROUP (ORDER BY [IssuedAt])) AS [Value]
            FROM [Invoices] WHERE [SubscriptionId] IS NOT NULL GROUP BY LEFT([Number], CHARINDEX('/', [Number]) - 1)
            """).ToArrayAsync();
        Assert.Equal(["sd:0", "sdr:-", "sdri:0,4", "si:0", "sii:-,-", "siir:-,-", "sir:0", "sird:0,-", "siri:0,4", "sirii:0,-,-", "siriri:0,4,5", "sp:-", "spr:-", "sri:-", "svi:-,0"],
            periods.Order(StringComparer.Ordinal));
    }

    /// <summary>One subscription; its renewals start at number 4, as when the coach typed that it was renewed three times before.</summary>
    private static string SubscriptionData(int index, string steps)
    {
        var sql = new StringBuilder($"""
            DECLARE @id uniqueidentifier = NEWID(), @start datetimeoffset = DATEADD(day, -100, SYSDATETIMEOFFSET()), @coach uniqueidentifier, @client uniqueidentifier,
                @currency uniqueidentifier = (SELECT TOP 1 [Id] FROM [Currencies]), @package uniqueidentifier = NEWID();
            SELECT TOP 1 @coach = [CoachId], @client = [Id] FROM [Clients];
            INSERT INTO [Packages] ([Id], [CoachId], [NameEn], [IsActive]) VALUES (@package, @coach, N'Package {index}', 1);
            INSERT INTO [Subscriptions] ([Id], [CoachId], [ClientId], [PackageId], [StartDate], [EndDate], [DurationMonths], [Price], [CurrencyId], [RenewalCount], [SuspendedForOverdueInvoice])
                VALUES (@id, @coach, @client, @package, @start, DATEADD(month, 1, @start), 1, 100, @currency, 3, 0);
            """);
        var renewal = 3;
        foreach (var (day, step) in steps.Index())
        {
            var at = $"DATEADD(day, {day}, @start)";
            if (step == 'r')
                sql.AppendLine().Append(CultureInfo.InvariantCulture, $"""
                    INSERT INTO [SubscriptionRenewals] ([Id], [CoachId], [SubscriptionId], [SequenceNumber], [PreviousEndDate], [NewEndDate], [DurationMonths], [Price], [CurrencyId], [RecordedAt])
                        VALUES (NEWID(), @coach, @id, {++renewal}, @start, @start, 1, 200, @currency, {at});
                    """);
            else if (step != 's')
                sql.AppendLine().Append(CultureInfo.InvariantCulture, $"""
                    INSERT INTO [Invoices] ([Id], [CoachId], [ClientId], [SubscriptionId], [Number], [CurrencyId], [Total], [Paid], [Status], [IssuedAt])
                        VALUES (NEWID(), @coach, @client, @id, N'{steps}/{day}', @currency, {(step == 'd' ? 150 : step == 'p' ? 200 : renewal == 3 ? 100 : 200)}, 0, N'{(step == 'v' ? "Voided" : "Issued")}', {at});
                    """);
        }
        return sql.ToString();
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
        INSERT INTO [CoachSettings] ([Id], [CoachId], [CheckInWeight], [DefaultMacroMode], [DeficitPercent], [ExtraActiveFactor], [FatGramsPerKg], [LightlyActiveFactor],
            [ModeratelyActiveFactor], [NutritionWeight], [OneRepMaxFormula], [ProteinGramsPerKg], [ReplacementRule], [SecondaryMuscleWeight], [SedentaryFactor], [SleepWeight],
            [StepsWeight], [SurplusPercent], [UpdatedAt], [VeryActiveFactor], [WaterWeight], [WorkoutWeight])
            VALUES (NEWID(), @coach, 20, N'Percentages', 20, 1.9, 1, 1.375, 1.55, 40, N'Epley', 2, N'SameCategory', 0.5, 1.2, 0, 0, 10, @now, 1.725, 0, 40);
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
