using System.Net;
using System.Net.Http.Json;
using CoachHub.API.Me;
using CoachHub.Application.Auth;
using CoachHub.Application.Clients;
using CoachHub.Application.Common.Models;
using CoachHub.Application.Dashboards;
using CoachHub.Application.Notifications;
using CoachHub.Application.Progress;
using CoachHub.Application.ReferenceData;
using CoachHub.Application.Settings;
using CoachHub.Domain.Communications;
using CoachHub.Domain.Progress;
using CoachHub.Infrastructure.Persistence;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;
using CoachHub.IntegrationTests.ReferenceData;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.Clients;

/// <summary>P24 on SQL Server: subscriptions that end soon and clients who go quiet, in the list, the filters and the dashboard.</summary>
public sealed class ClientAttentionTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [Fact]
    public async Task Subscriptions_that_end_soon_are_listed_counted_and_notified_once_per_end_date()
    {
        var s = await SetUpAsync();
        async Task<ClientResponse> SubscribedAsync(string name, int endsInDays)
        {
            var client = await s.ClientAsync(name, Today.AddDays(-60));
            await s.EndingAsync(client.Id, Today.AddDays(endsInDays));
            return client;
        }
        var soon = await SubscribedAsync("Soon", 5);
        var later = await SubscribedAsync("Later", 12);
        await SubscribedAsync("Over", -3);
        var continued = await SubscribedAsync("Continued", 4);
        await s.SubscribeAsync(continued.Id, Today.AddDays(4));
        var suspended = await SubscribedAsync("Suspended", 5);
        var paused = (await s.Coach.GetFromJsonAsync<ClientDetailResponse>($"/api/v1/clients/{suspended.Id}"))!.Subscriptions.Single();
        (await s.Coach.PostAsJsonAsync($"/api/v1/clients/{suspended.Id}/subscriptions/{paused.Id}/suspend", new SubscriptionSuspendInput("Travel"))).EnsureSuccessStatusCode();

        await s.ExpectAsync("endsSoon=true", x => x.EndingSoonCount, "Soon");
        var listed = (await s.ListAsync("")).ToDictionary(x => x.Name);
        Assert.Equal([$"Soon {s.Tag}"], listed.Values.Where(x => x.EndsSoon).Select(x => x.Name));
        Assert.Equal((Today.AddDays(5), Today.AddDays(-3)), (listed[$"Soon {s.Tag}"].SubscriptionEndsOn!.Value, listed[$"Over {s.Tag}"].SubscriptionEndsOn!.Value));

        // Both are told once per end date; the client's Home shows the date.
        var portal = (await factory.CreateSignedInAccountAsync(AuthRoles.Client, s.CoachId, soon.Id)).Http;
        await ScanAsync();
        await ScanAsync();
        var notice = Assert.Single(await InboxAsync(portal), x => x.Event == NotificationEvent.SubscriptionEndingSoon);
        Assert.Equal(("Your subscription ends soon", "/app"), (notice.Title, notice.Link));
        Assert.Equal($"/clients/{soon.Id}", Assert.Single(await InboxAsync(s.Coach), x => x.Event == NotificationEvent.SubscriptionEndingSoon).Link);
        var home = (await portal.GetFromJsonAsync<MyHomeResponse>("/api/v1/me/home"))!.Client.Client;
        Assert.Equal((true, Today.AddDays(5)), (home.EndsSoon, home.SubscriptionEndsOn!.Value));

        // The coach's own number of days (1–60); the renewal of a client who was told ends it.
        await s.SettingsAsync(14, null);
        await s.ExpectAsync("endsSoon=true", x => x.EndingSoonCount, "Later", "Soon");
        await s.RenewAsync(soon.Id);
        await s.ExpectAsync("endsSoon=true", x => x.EndingSoonCount, "Later");
        await ScanAsync();
        Assert.Single(await InboxAsync(portal), x => x.Event == NotificationEvent.SubscriptionEndingSoon);
        Assert.Contains(await InboxAsync(s.Coach), x => x.Event == NotificationEvent.SubscriptionEndingSoon && x.Link == $"/clients/{later.Id}");
        Assert.Equal(HttpStatusCode.BadRequest, (await s.PutSettingsAsync(61, null)).StatusCode);
    }

    [Fact]
    public async Task Clients_who_record_nothing_are_quiet()
    {
        var s = await SetUpAsync();
        var silent = await s.ClientAsync("Silent", Today.AddDays(-30));
        var busy = await s.ClientAsync("Busy", Today.AddDays(-30));
        await s.ClientAsync("New", Today.AddDays(-4));
        var busyPortal = (await factory.CreateSignedInAccountAsync(AuthRoles.Client, s.CoachId, busy.Id)).Http;
        // The entry is about an older day; what counts is that it was recorded now.
        (await busyPortal.PutAsJsonAsync($"/api/v1/me/progress/weight/{Today.AddDays(-20):yyyy-MM-dd}", new WeightInput(80, null))).EnsureSuccessStatusCode();
        // Signing in and chatting do not count.
        var silentPortal = (await factory.CreateSignedInAccountAsync(AuthRoles.Client, s.CoachId, silent.Id)).Http;
        (await silentPortal.PostAsJsonAsync("/api/v1/me/chat/messages", new { text = "Hello", mediaIds = Array.Empty<Guid>() })).EnsureSuccessStatusCode();

        // Without subscriptions every active client counts.
        await s.ExpectAsync("quiet=true", x => x.QuietCount, "Silent");
        var listed = (await s.ListAsync("")).ToDictionary(x => x.Name);
        Assert.Equal((Today, false), (listed[$"Busy {s.Tag}"].LastActivityOn!.Value, listed[$"Busy {s.Tag}"].IsQuiet!.Value));
        Assert.Equal(((DateOnly?)null, true), (listed[$"Silent {s.Tag}"].LastActivityOn, listed[$"Silent {s.Tag}"].IsQuiet!.Value));
        Assert.Equal(((DateOnly?)null, (bool?)null), await HomeFlagsAsync(silentPortal));
        Assert.Equal(((DateOnly?)null, (bool?)null), await HomeFlagsAsync(busyPortal));

        // Exactly the coach's number of days without an entry is quiet; one less is not.
        await RecordedAsync(busy.Id, 5);
        await s.ExpectAsync("quiet=true", x => x.QuietCount, "Busy", "Silent");
        await RecordedAsync(busy.Id, 4);
        await s.ExpectAsync("quiet=true", x => x.QuietCount, "Silent");
        await s.SettingsAsync(null, 3);
        await s.ExpectAsync("quiet=true", x => x.QuietCount, "Busy", "New", "Silent");
        await s.SettingsAsync(null, 5);

        // Once the coach sells subscriptions, only clients with a running one count, from its first week on.
        await s.SubscribeAsync(busy.Id, Today.AddDays(-25));
        await s.ExpectAsync("quiet=true", x => x.QuietCount);
        await s.SubscribeAsync(silent.Id, Today.AddDays(-3));
        await s.ExpectAsync("quiet=true", x => x.QuietCount);
        await s.SubscribeAsync(silent.Id, Today.AddDays(-10));
        await s.ExpectAsync("quiet=true", x => x.QuietCount, "Silent");
        // It is a flag beside the status, and it combines with the other filters.
        Assert.Equal(Domain.Clients.ClientStatus.OnTrack, Assert.Single(await s.ListAsync("quiet=true&status=OnTrack")).Status);
        Assert.Empty(await s.ListAsync("quiet=true&endsSoon=true"));
        Assert.Equal(HttpStatusCode.BadRequest, (await s.PutSettingsAsync(null, 1)).StatusCode);
    }

    private async Task RecordedAsync(Guid clientId, int daysAgo)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<CoachHubDbContext>().Set<WeightEntry>().IgnoreQueryFilters().Where(x => x.ClientId == clientId)
            .ExecuteUpdateAsync(x => x.SetProperty(entry => entry.UpdatedAt, new DateTimeOffset(Today.AddDays(-daysAgo), new TimeOnly(23, 59), TimeSpan.Zero)));
    }

    private static async Task<(DateOnly?, bool?)> HomeFlagsAsync(HttpClient portal)
    {
        var client = (await portal.GetFromJsonAsync<MyHomeResponse>("/api/v1/me/home"))!.Client.Client;
        return (client.LastActivityOn, client.IsQuiet);
    }

    private async Task ScanAsync()
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<EventNotificationScanner>().ScanAsync(CancellationToken.None);
    }

    private static async Task<IReadOnlyList<InboxItem>> InboxAsync(HttpClient http) =>
        (await http.GetFromJsonAsync<PagedResult<InboxItem>>("/api/v1/inbox?pageSize=50"))!.Items;

    private async Task<Setup> SetUpAsync()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        using var admin = factory.CreateAdminClient();
        var currency = await ReadAsync<CurrencyResponse>(await admin.PostAsJsonAsync("/api/v1/reference-data/currencies",
            new CurrencyInput(TestCurrencies.NextCode(), "Attention currency", "$", true)));
        async Task<Setup> CoachAsync()
        {
            var coachId = await factory.CreateCoachAsync();
            var coach = (await factory.CreateSignedInAccountAsync(AuthRoles.Coach, coachId)).Http;
            var package = await ReadAsync<PackageResponse>(await coach.PostAsJsonAsync("/api/v1/reference-data/packages", new PackageInput("Package " + tag, null, null, true)));
            return new(coachId, coach, package.Id, currency.Id, tag);
        }
        // Another coach's clients in the same situations must never show up.
        var other = await CoachAsync();
        var ending = await other.ClientAsync("Elsewhere", Today.AddDays(-40));
        await other.EndingAsync(ending.Id, Today.AddDays(5));
        return await CoachAsync();
    }

    private sealed record Setup(Guid CoachId, HttpClient Coach, Guid PackageId, Guid CurrencyId, string Tag)
    {
        public async Task<ClientResponse> ClientAsync(string name, DateOnly joined) =>
            await ReadAsync<ClientResponse>(await Coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput($"{name} {Tag}", null, null, joined)));

        public async Task SubscribeAsync(Guid clientId, DateOnly start) => await SubscribeAsync(clientId, start, 1);

        /// <summary>A running subscription with exactly this end date; not every start day reaches the 31st in one month.</summary>
        public async Task EndingAsync(Guid clientId, DateOnly end)
        {
            var months = Enumerable.Range(1, 12).First(x => end.AddMonths(-x).AddMonths(x) == end);
            Assert.Equal(end, (await SubscribeAsync(clientId, end.AddMonths(-months), months)).EndDate);
        }

        private async Task<SubscriptionResponse> SubscribeAsync(Guid clientId, DateOnly start, int months) =>
            await ReadAsync<SubscriptionResponse>(await Coach.PostAsJsonAsync($"/api/v1/clients/{clientId}/subscriptions",
                new SubscriptionInput(PackageId, start, months, 100, CurrencyId, null, 0)));

        public async Task RenewAsync(Guid clientId)
        {
            var id = (await Coach.GetFromJsonAsync<ClientDetailResponse>($"/api/v1/clients/{clientId}"))!.Subscriptions.Single().Id;
            await ReadAsync<SubscriptionResponse>(await Coach.PostAsJsonAsync($"/api/v1/clients/{clientId}/subscriptions/{id}/renewals", new SubscriptionRenewalInput(1, 100, CurrencyId, null)));
        }

        public async Task<HttpResponseMessage> PutSettingsAsync(int? endingSoonDays, int? quietDays)
        {
            var now = (await Coach.GetFromJsonAsync<CoachSettingsResponse>("/api/v1/settings/coach"))!;
            return await Coach.PutAsJsonAsync("/api/v1/settings/coach", new CoachSettingsInput(now.ActivityFactors, now.DeficitPercent, now.SurplusPercent,
                now.ProteinGramsPerKg, now.FatGramsPerKg, now.DefaultMacroMode, now.AdherenceWeights, now.ReplacementRule,
                EndingSoonDays: endingSoonDays, QuietDays: quietDays));
        }

        /// <summary>Saves one of the two numbers; the one left out keeps its value.</summary>
        public async Task SettingsAsync(int? endingSoonDays, int? quietDays)
        {
            var saved = await ReadAsync<CoachSettingsResponse>(await PutSettingsAsync(endingSoonDays, quietDays));
            Assert.Equal((endingSoonDays ?? 7, quietDays ?? 5), (saved.EndingSoonDays, saved.QuietDays));
        }

        public async Task<IReadOnlyList<ClientResponse>> ListAsync(string filter) =>
            (await Coach.GetFromJsonAsync<PagedResult<ClientResponse>>($"/api/v1/clients?pageSize=50&{filter}"))!.Items;

        /// <summary>The filter lists exactly these clients, and the dashboard counts as many.</summary>
        public async Task ExpectAsync(string filter, Func<CoachDashboard, int> count, params string[] names)
        {
            Assert.Equal(names.Select(x => $"{x} {Tag}"), (await ListAsync(filter)).Select(x => x.Name).Order(StringComparer.Ordinal));
            Assert.Equal(names.Length, count((await Coach.GetFromJsonAsync<CoachDashboard>("/api/v1/dashboard/coach"))!));
        }
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
