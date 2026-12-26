using System.Net;
using System.Net.Http.Json;
using CoachHub.Application.Auth;
using CoachHub.Application.Clients;
using CoachHub.Infrastructure.Auth.Persistence;
using CoachHub.Infrastructure.Persistence;
using CoachHub.IntegrationTests.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.Persistence;

/// <summary>Two devices or a double tap: the same request at the same moment never answers 500.</summary>
public sealed class SimultaneousRequestTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    [Fact]
    public async Task One_account_signs_in_on_several_devices_at_once()
    {
        var account = await factory.CreateSignedInAccountAsync(AuthRoles.Coach, await factory.CreateCoachAsync());

        var answers = await AtOnceAsync(() => factory.CreateClient().PostAsJsonAsync("/api/v1/auth/login",
            new { login = account.Email, password = TestIdentities.AccountPassword }));

        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.OK, answer.StatusCode));
        using var scope = factory.Services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<CoachHubDbContext>().Set<User>().AsNoTracking().SingleAsync(x => x.Email == account.Email);
        Assert.NotNull(user.LastLoginAt);
        Assert.Equal(0, user.AccessFailedCount);
    }

    [Fact]
    public async Task The_first_save_wins_and_the_others_are_told_to_reload()
    {
        var coach = await factory.CreateCoachClientAsync();
        var created = await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Simultaneous", null, null, null));
        var client = (await created.Content.ReadFromJsonAsync<ClientResponse>())!;

        // Neither row exists yet, so every request tries to add it.
        foreach (var (uri, body) in new (string, object)[]
        {
            ($"/api/v1/clients/{client.Id}/calendar/training-days", new { weekdays = new[] { "Monday" } }),
            ($"/api/v1/clients/{client.Id}/profile", new { })
        })
        {
            var answers = await AtOnceAsync(() => coach.PutAsJsonAsync(uri, body));

            Assert.Contains(answers, answer => answer.StatusCode == HttpStatusCode.OK);
            foreach (var refused in answers.Where(answer => answer.StatusCode != HttpStatusCode.OK))
            {
                Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
                Assert.Equal("The entry was changed at the same time. Reload and try again.",
                    (await refused.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
            }
        }
    }

    private static Task<HttpResponseMessage[]> AtOnceAsync(Func<Task<HttpResponseMessage>> request) =>
        Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(request)));
}
