using System.Net;
using System.Net.Http.Json;
using CoachHub.Application.Auth;
using CoachHub.Application.Clients;
using CoachHub.Application.CoachPlans;
using CoachHub.Application.Common.Models;
using CoachHub.Application.Notifications;
using CoachHub.Application.Progress;
using CoachHub.Application.ReferenceData;
using CoachHub.Domain.Auditing;
using CoachHub.Domain.Clients;
using CoachHub.Domain.Communications;
using CoachHub.Infrastructure.Persistence;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;
using CoachHub.IntegrationTests.ReferenceData;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.Tenancy;

/// <summary>P29 on SQL Server: a client moves to another coach only when the client and then the new coach agree.</summary>
public sealed class ClientHandoverTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [Fact]
    public async Task The_client_agrees_first_then_the_new_coach_and_only_then_the_client_moves()
    {
        var s = await SetUpAsync();
        var stranger = await factory.CreateCoachClientAsync();
        (await s.Portal.PutAsJsonAsync($"/api/v1/me/progress/weight/{Today:yyyy-MM-dd}", new WeightInput(80.5m, null))).EnsureSuccessStatusCode();
        var body = $"/api/v1/clients/{s.ClientId}/progress/body?from={Today.AddDays(-7):yyyy-MM-dd}&to={Today:yyyy-MM-dd}";

        var offer = await OfferAsync(s, "  " + s.To.Email.ToUpperInvariant() + " ");
        Assert.Equal((HandoverStatus.AwaitingClient, "New coach", "Please take good care"), (offer.Status, offer.ToCoachName, offer.Message));

        // The new coach learns nothing and can do nothing before the client agrees.
        Assert.Empty((await ListAsync(s.To.Http)).Incoming);
        Assert.Empty(await InboxAsync(s.To.Http));
        Assert.Equal(HttpStatusCode.NotFound, (await s.To.Http.PostAsync($"/api/v1/handovers/{offer.Id}/accept", null)).StatusCode);

        var mine = Assert.Single(await MineAsync(s.Portal));
        Assert.Equal((offer.Id, "Old coach", "New coach"), (mine.Id, mine.FromCoachName, mine.ToCoachName));
        Assert.Contains(await InboxAsync(s.Portal), x => x.Event == NotificationEvent.ClientHandover && x.Title.Contains("New coach"));
        (await s.Portal.PostAsync($"/api/v1/me/handovers/{offer.Id}/accept", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await s.Portal.PostAsync($"/api/v1/me/handovers/{offer.Id}/accept", null)).StatusCode);

        // Now the new coach sees the name and the note, but still nothing of the client's data.
        var incoming = Assert.Single((await ListAsync(s.To.Http)).Incoming);
        Assert.Equal((offer.Id, s.ClientName, "Old coach"), (incoming.Id, incoming.ClientName, incoming.FromCoachName));
        Assert.Contains(await InboxAsync(s.To.Http), x => x.Title == $"Old coach offers you a client: {s.ClientName}");
        Assert.Equal(HttpStatusCode.NotFound, (await s.To.Http.GetAsync(body)).StatusCode);
        Assert.Empty((await ListAsync(stranger)).Incoming);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync($"/api/v1/handovers/{offer.Id}/accept", null)).StatusCode);
        // The coach who offers cannot accept for the other one.
        Assert.Equal(HttpStatusCode.NotFound, (await s.From.Http.PostAsync($"/api/v1/handovers/{offer.Id}/accept", null)).StatusCode);

        (await s.To.Http.PostAsync($"/api/v1/handovers/{offer.Id}/accept", null)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK, (await s.To.Http.GetAsync(body)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.From.Http.GetAsync($"/api/v1/clients/{s.ClientId}")).StatusCode);
        Assert.Empty((await ListAsync(s.To.Http)).Incoming);
        Assert.Empty((await ListAsync(s.From.Http)).Offered);
        Assert.Contains(await InboxAsync(s.From.Http), x => x.Title == $"{s.ClientName} moved to New coach");
        // The person who accepted is in the trail, not "the system".
        using var scope = factory.Services.CreateScope();
        var moved = await scope.ServiceProvider.GetRequiredService<CoachHubDbContext>().Set<AuditEntry>()
            .SingleAsync(x => x.EntityType == "ClientTransfer" && x.ClientId == s.ClientId);
        Assert.Equal((AuditActorKind.Coach, s.To.UserId, s.ToId), (moved.ActorKind, moved.ActorUserId!.Value, moved.CoachId!.Value));
    }

    [Fact]
    public async Task Either_side_can_say_no_and_an_offer_can_be_cancelled_or_lapse()
    {
        var s = await SetUpAsync();
        var path = $"/api/v1/clients/{s.ClientId}/handover";

        var offer = await OfferAsync(s);
        Assert.Equal(HttpStatusCode.Conflict, (await s.From.Http.PostAsJsonAsync(path, new HandoverOfferInput(s.To.Email, null))).StatusCode);
        (await s.Portal.PostAsync($"/api/v1/me/handovers/{offer.Id}/decline", null)).EnsureSuccessStatusCode();
        Assert.Contains(await InboxAsync(s.From.Http), x => x.Title == $"{s.ClientName} declined the handover");
        Assert.Empty(await InboxAsync(s.To.Http));

        offer = await OfferAsync(s);
        (await s.Portal.PostAsync($"/api/v1/me/handovers/{offer.Id}/accept", null)).EnsureSuccessStatusCode();
        (await s.To.Http.PostAsync($"/api/v1/handovers/{offer.Id}/decline", null)).EnsureSuccessStatusCode();
        Assert.Contains(await InboxAsync(s.From.Http), x => x.Title == "New coach declined the handover");
        Assert.Contains(await InboxAsync(s.Portal), x => x.Title == "You stay with Old coach");

        offer = await OfferAsync(s);
        (await s.Portal.PostAsync($"/api/v1/me/handovers/{offer.Id}/accept", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await s.From.Http.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.From.Http.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await s.To.Http.PostAsync($"/api/v1/handovers/{offer.Id}/accept", null)).StatusCode);

        // A lapsed offer can't be accepted and doesn't stand in the way of a new one.
        offer = await OfferAsync(s);
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<CoachHubDbContext>().Set<ClientHandover>().Where(x => x.Id == offer.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(row => row.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.Empty(await MineAsync(s.Portal));
        Assert.Equal(HttpStatusCode.Conflict, (await s.Portal.PostAsync($"/api/v1/me/handovers/{offer.Id}/accept", null)).StatusCode);
        await OfferAsync(s);
        Assert.Equal(HttpStatusCode.OK, (await s.From.Http.GetAsync($"/api/v1/clients/{s.ClientId}")).StatusCode);
    }

    [Fact]
    public async Task An_offer_needs_an_active_coach_and_a_client_who_can_answer()
    {
        var s = await SetUpAsync();
        var path = $"/api/v1/clients/{s.ClientId}/handover";
        foreach (var email in new[] { "", "nobody@example.test", s.From.Email })
            Assert.Equal(HttpStatusCode.BadRequest, (await s.From.Http.PostAsJsonAsync(path, new HandoverOfferInput(email, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await s.From.Http.PostAsJsonAsync(path, new HandoverOfferInput(s.To.Email, new string('x', 501)))).StatusCode);
        // Another coach's client is not found.
        Assert.Equal(HttpStatusCode.NotFound, (await s.To.Http.PostAsJsonAsync(path, new HandoverOfferInput(s.From.Email, null))).StatusCode);

        var silent = await ReadAsync<ClientResponse>(await s.From.Http.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("No login", null, null, null)));
        Assert.Equal(HttpStatusCode.Conflict, (await s.From.Http.PostAsJsonAsync($"/api/v1/clients/{silent.Id}/handover", new HandoverOfferInput(s.To.Email, null))).StatusCode);
    }

    [Fact]
    public async Task A_full_workspace_refuses_the_client_and_nothing_moves()
    {
        var s = await SetUpAsync();
        var offer = await OfferAsync(s);
        (await s.Portal.PostAsync($"/api/v1/me/handovers/{offer.Id}/accept", null)).EnsureSuccessStatusCode();
        using var admin = factory.CreateAdminClient();
        var currency = await ReadAsync<CurrencyResponse>(await admin.PostAsJsonAsync("/api/v1/reference-data/currencies",
            new CurrencyInput(TestCurrencies.NextCode(), "Handover currency", null)));
        var plan = await ReadAsync<PlatformPlanResponse>(await admin.PostAsJsonAsync("/api/v1/admin/plans",
            new PlatformPlanInput("Small " + s.ClientName, null, 1, currency.Id, 1, 1, null, true)));
        (await admin.PutAsJsonAsync($"/api/v1/admin/coaches/{s.ToId}/plan", new CoachSubscriptionInput(
            plan.Id, plan.Price, plan.CurrencyId, plan.BillingMonths, 1, null, false, Today.AddDays(30)))).EnsureSuccessStatusCode();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoachHubDbContext>();
            db.Add(Client.Create(s.ToId, "Already here", null, null, Today));
            await db.SaveChangesAsync();
        }

        var refused = await s.To.Http.PostAsync($"/api/v1/handovers/{offer.Id}/accept", null);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("1 active clients", await refused.Content.ReadAsStringAsync());
        // The answer was rolled back with the move, so the coach can make room and try again.
        Assert.Single((await ListAsync(s.To.Http)).Incoming);
        Assert.Equal(HttpStatusCode.OK, (await s.From.Http.GetAsync($"/api/v1/clients/{s.ClientId}")).StatusCode);
    }

    [Fact]
    public async Task Accepting_and_cancelling_at_the_same_moment_has_one_winner()
    {
        for (var round = 0; round < 3; round++)
        {
            var s = await SetUpAsync();
            var offer = await OfferAsync(s);
            (await s.Portal.PostAsync($"/api/v1/me/handovers/{offer.Id}/accept", null)).EnsureSuccessStatusCode();
            var answers = await Task.WhenAll(
                s.To.Http.PostAsync($"/api/v1/handovers/{offer.Id}/accept", null),
                s.From.Http.DeleteAsync($"/api/v1/clients/{s.ClientId}/handover"));
            Assert.Single(answers, x => x.IsSuccessStatusCode);
            Assert.All(answers.Where(x => !x.IsSuccessStatusCode), x => Assert.True(x.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.NotFound, x.StatusCode.ToString()));
            var owner = answers[0].IsSuccessStatusCode ? s.To.Http : s.From.Http;
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/api/v1/clients/{s.ClientId}")).StatusCode);
        }
    }

    private sealed record Setup(SignedInAccount From, SignedInAccount To, Guid ToId, HttpClient Portal, Guid ClientId, string ClientName);

    private async Task<Setup> SetUpAsync()
    {
        var fromId = await factory.CreateCoachAsync("Old coach");
        var toId = await factory.CreateCoachAsync("New coach");
        var from = await factory.CreateSignedInAccountAsync(AuthRoles.Coach, fromId);
        var to = await factory.CreateSignedInAccountAsync(AuthRoles.Coach, toId);
        var name = "Mona " + Guid.NewGuid().ToString("N")[..6];
        var client = await ReadAsync<ClientResponse>(await from.Http.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput(name, null, null, null)));
        var portal = await factory.CreateSignedInAccountAsync(AuthRoles.Client, fromId, client.Id);
        return new(from, to, toId, portal.Http, client.Id, name);
    }

    private static async Task<HandoverResponse> OfferAsync(Setup s, string? email = null) => await ReadAsync<HandoverResponse>(
        await s.From.Http.PostAsJsonAsync($"/api/v1/clients/{s.ClientId}/handover", new HandoverOfferInput(email ?? s.To.Email, "Please take good care")));

    private static async Task<HandoversResponse> ListAsync(HttpClient http) => (await http.GetFromJsonAsync<HandoversResponse>("/api/v1/handovers"))!;

    private static async Task<IReadOnlyList<MyHandoverResponse>> MineAsync(HttpClient http) =>
        (await http.GetFromJsonAsync<IReadOnlyList<MyHandoverResponse>>("/api/v1/me/handovers"))!;

    private static async Task<IReadOnlyList<InboxItem>> InboxAsync(HttpClient http) =>
        (await http.GetFromJsonAsync<PagedResult<InboxItem>>("/api/v1/inbox"))!.Items;

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
