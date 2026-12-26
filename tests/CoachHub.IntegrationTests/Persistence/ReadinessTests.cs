using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using CoachHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.Persistence;

/// <summary>The anonymous readiness probe: ready only with an answering, fully migrated database, and it says no more than that.</summary>
public sealed class ReadinessTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    [Fact]
    public async Task Readiness_follows_the_database_and_liveness_does_not()
    {
        using var anonymous = factory.CreateClient();
        await ExpectAsync(anonymous, HttpStatusCode.OK, """{"status":"ready"}""");

        await using var db = factory.Database.CreateContext();
        var last = db.Database.GetMigrations().Last();
        await db.Database.ExecuteSqlAsync($"UPDATE [__EFMigrationsHistory] SET [MigrationId] = N'missing' WHERE [MigrationId] = {last}");
        await ExpectAsync(anonymous, HttpStatusCode.ServiceUnavailable, """{"status":"unavailable"}""");
        await db.Database.ExecuteSqlAsync($"UPDATE [__EFMigrationsHistory] SET [MigrationId] = {last} WHERE [MigrationId] = N'missing'");
        await ExpectAsync(anonymous, HttpStatusCode.OK, """{"status":"ready"}""");

        await db.Database.EnsureDeletedAsync();
        await ExpectAsync(anonymous, HttpStatusCode.ServiceUnavailable, """{"status":"unavailable"}""");
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task A_server_that_accepts_connections_but_never_answers_is_reported_within_the_limit()
    {
        using var frozen = new TcpListener(IPAddress.Loopback, 0);
        frozen.Start();
        await using var services = new ServiceCollection().AddLogging().AddSingleton<DatabaseReadiness>()
            .AddDbContext<CoachHubDbContext>(options => options.UseSqlServer(
                $"Server=127.0.0.1,{((IPEndPoint)frozen.LocalEndpoint).Port};Database=X;User Id=x;Password=x;TrustServerCertificate=True;Connect Timeout=30"))
            .BuildServiceProvider();
        var readiness = services.GetRequiredService<DatabaseReadiness>();

        var clock = Stopwatch.StartNew();
        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => readiness.IsReadyAsync(CancellationToken.None)));

        Assert.All(answers, Assert.False);
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 8);
    }

    private static async Task ExpectAsync(HttpClient http, HttpStatusCode status, string body)
    {
        var response = await http.GetAsync("/health/ready");
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(body, await response.Content.ReadAsStringAsync());
        Assert.True(response.Headers.CacheControl?.NoStore);
    }
}
