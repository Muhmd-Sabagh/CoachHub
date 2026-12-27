using System.Net;
using System.Net.Http.Json;
using CoachHub.Application.Clients;
using CoachHub.Application.Coaches;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;

namespace CoachHub.IntegrationTests.Clients;

/// <summary>Accounts created at the same moment, the first ones included, don't refuse each other (QA, 2026-12-26).</summary>
public sealed class SimultaneousAccountTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    private const int Simultaneous = 8;

    [Fact]
    public async Task Coaches_invite_clients_at_the_same_moment()
    {
        var coaches = new List<HttpClient>();
        for (var i = 0; i < Simultaneous; i++) coaches.Add(factory.CreateCoachClient(await factory.CreateCoachAsync()));
        for (var round = 0; round < 3; round++)
        {
            var responses = await Task.WhenAll(coaches.Select(coach => Task.Run(() => coach.PostAsJsonAsync("/api/v1/clients",
                new ClientCreateInput("Invited", null, $"{Guid.NewGuid():N}@example.test", null, Invite: true)))));
            Assert.All(responses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
        }
    }

    [Fact]
    public async Task An_administrator_adds_coaches_at_the_same_moment()
    {
        using var admin = factory.CreateAdminClient();
        var responses = await Task.WhenAll(Enumerable.Range(0, Simultaneous).Select(_ => Task.Run(() => admin.PostAsJsonAsync("/api/v1/admin/coaches",
            new CoachCreateInput("Coach", $"{Guid.NewGuid():N}@example.test", null, null)))));
        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
    }
}
