using System.Net;
using Microsoft.EntityFrameworkCore;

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

    private static async Task ExpectAsync(HttpClient http, HttpStatusCode status, string body)
    {
        var response = await http.GetAsync("/health/ready");
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(body, await response.Content.ReadAsStringAsync());
        Assert.True(response.Headers.CacheControl?.NoStore);
    }
}
