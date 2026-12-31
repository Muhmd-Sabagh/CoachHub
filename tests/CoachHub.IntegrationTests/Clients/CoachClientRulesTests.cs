using System.Net;
using System.Net.Http.Json;
using CoachHub.Application.Billing;
using CoachHub.Application.Clients;
using CoachHub.Application.ReferenceData;
using CoachHub.Application.Settings;
using CoachHub.Domain.Billing;
using CoachHub.Domain.Clients;
using CoachHub.Domain.Settings;
using CoachHub.Infrastructure.Persistence;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;
using CoachHub.IntegrationTests.ReferenceData;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.Clients;

/// <summary>P29 on SQL Server: each coach's own rules for their clients, over the Administrator's default.</summary>
public sealed class CoachClientRulesTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    private const string Url = "/api/v1/settings/subscriptions";
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [Fact]
    public async Task Each_coach_sets_their_own_rules_and_the_rest_follows_the_administrator()
    {
        using var admin = factory.CreateAdminClient();
        var a = await SetUpAsync(-90);
        var b = await SetUpAsync(-90);
        var defaults = await ReadAsync(await admin.PutAsJsonAsync(Url, new SubscriptionSettingsInput([1, 3], [])));
        Assert.False((await a.Coach.GetFromJsonAsync<SubscriptionSettingsResponse>(Url))!.HasOwnRules);

        // Coach A blocks an expired client's files and opens progress; the unchanged cells are not stored.
        var input = Input(defaults, [1, 2, 12], null, (ClientFeature.Files, FeatureAccess.Blocked), (ClientFeature.Progress, FeatureAccess.Full));
        var own = await ReadAsync(await a.Coach.PutAsJsonAsync(Url, input));
        Assert.True(own.HasOwnRules);
        Assert.Equal([1, 2, 12], own.DurationPresets);
        Assert.Equal([ClientFeature.Progress, ClientFeature.Files], own.Rules.Where(x => !x.IsDefault).Select(x => x.Feature));
        Assert.Equal((FeatureAccess.Blocked, FeatureAccess.Full), (await AccessAsync(a, ClientFeature.Files), await AccessAsync(a, ClientFeature.Progress)));
        Assert.Equal(HttpStatusCode.Forbidden, (await a.Portal.GetAsync("/api/v1/me/files")).StatusCode);

        // Neither the other coach nor the default changed.
        Assert.Equal((FeatureAccess.ReadOnly, FeatureAccess.ReadOnly), (await AccessAsync(b, ClientFeature.Files), await AccessAsync(b, ClientFeature.Progress)));
        Assert.Equal([1, 3], (await b.Coach.GetFromJsonAsync<SubscriptionSettingsResponse>(Url))!.DurationPresets);
        Assert.All((await admin.GetFromJsonAsync<SubscriptionSettingsResponse>(Url))!.Rules, x => Assert.True(x.IsDefault));

        // The Administrator's later change reaches coach B, and coach A where they set nothing.
        await ReadAsync(await admin.PutAsJsonAsync(Url, Input(defaults, [1, 6], null, (ClientFeature.Files, FeatureAccess.Full), (ClientFeature.Chat, FeatureAccess.Blocked))));
        Assert.Equal((FeatureAccess.Blocked, FeatureAccess.Blocked), (await AccessAsync(a, ClientFeature.Files), await AccessAsync(a, ClientFeature.Chat)));
        Assert.Equal((FeatureAccess.Full, FeatureAccess.Blocked), (await AccessAsync(b, ClientFeature.Files), await AccessAsync(b, ClientFeature.Chat)));
        Assert.Equal([1, 6], (await b.Coach.GetFromJsonAsync<SubscriptionSettingsResponse>(Url))!.DurationPresets);

        // Changing one of their own cells again, then going back to the default.
        await ReadAsync(await a.Coach.PutAsJsonAsync(Url, input with { Rules = [new(SubscriptionStatus.Expired, ClientFeature.Files, FeatureAccess.ReadOnly)] }));
        Assert.Equal(FeatureAccess.ReadOnly, await AccessAsync(a, ClientFeature.Files));
        var reset = await ReadAsync(await a.Coach.DeleteAsync(Url));
        Assert.False(reset.HasOwnRules);
        Assert.Equal([1, 6], reset.DurationPresets);
        Assert.Equal(FeatureAccess.Full, await AccessAsync(a, ClientFeature.Files));

        Assert.Equal(HttpStatusCode.BadRequest, (await a.Coach.PutAsJsonAsync(Url, input with { DurationPresets = [0] })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Coach.PutAsJsonAsync(Url, input with { OverdueSuspensionDays = 91 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await a.Portal.PutAsJsonAsync(Url, input)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.DeleteAsync(Url)).StatusCode);
        await ReadAsync(await admin.PutAsJsonAsync(Url, new SubscriptionSettingsInput([1, 3, 6, 12], [])));
    }

    [Fact]
    public async Task Overdue_invoices_suspend_by_the_rule_of_the_coach_who_sold_the_subscription()
    {
        using var admin = factory.CreateAdminClient();
        var strict = await SetUpAsync(-10);
        var never = await SetUpAsync(-10);
        var follows = await SetUpAsync(-10);
        foreach (var x in new[] { strict, never, follows }) await OverdueInvoiceAsync(x, days: 5);

        // The default is off; one coach suspends after three days.
        await ReadAsync(await strict.Coach.PutAsJsonAsync(Url, new SubscriptionSettingsInput([1, 3, 6, 12], [], 3)));
        await RunPassAsync();
        Assert.Equal((SubscriptionStatus.Suspended, SubscriptionStatus.Active, SubscriptionStatus.Active),
            (await StatusAsync(strict), await StatusAsync(never), await StatusAsync(follows)));

        // The Administrator turns it on for everyone; a coach who chose "never" keeps that.
        await ReadAsync(await admin.PutAsJsonAsync(Url, new SubscriptionSettingsInput([1, 3, 6, 12], [], 1)));
        Assert.Null((await ReadAsync(await never.Coach.PutAsJsonAsync(Url, new SubscriptionSettingsInput([1, 3, 6, 12], [], null)))).OverdueSuspensionDays);
        await RunPassAsync();
        Assert.Equal((SubscriptionStatus.Suspended, SubscriptionStatus.Active, SubscriptionStatus.Suspended),
            (await StatusAsync(strict), await StatusAsync(never), await StatusAsync(follows)));

        // A coach who allows more days gets their client back at the next pass.
        await ReadAsync(await strict.Coach.PutAsJsonAsync(Url, new SubscriptionSettingsInput([1, 3, 6, 12], [], 30)));
        await RunPassAsync();
        Assert.Equal(SubscriptionStatus.Active, await StatusAsync(strict));
        await ReadAsync(await admin.PutAsJsonAsync(Url, new SubscriptionSettingsInput([1, 3, 6, 12], [])));
    }

    /// <summary>All cells as the screen sends them, with these changes for expired clients.</summary>
    private static SubscriptionSettingsInput Input(
        SubscriptionSettingsResponse from, int[] presets, int? overdue, params (ClientFeature Feature, FeatureAccess Access)[] expired) =>
        new(presets, from.Rules.Select(x => x.Status == SubscriptionStatus.Expired && expired.Any(e => e.Feature == x.Feature)
            ? x with { Access = expired.Single(e => e.Feature == x.Feature).Access } : x).ToArray(), overdue);

    private sealed record Workspace(HttpClient Coach, HttpClient Portal, Guid ClientId, Guid SubscriptionId, Guid CurrencyId);

    /// <summary>A coach with one client whose one- or three-month subscription started this many days ago.</summary>
    private async Task<Workspace> SetUpAsync(int startedDays)
    {
        var coachId = await factory.CreateCoachAsync();
        var coach = factory.CreateCoachClient(coachId);
        using var admin = factory.CreateAdminClient();
        var package = await ReadAsync<PackageResponse>(await coach.PostAsJsonAsync("/api/v1/reference-data/packages",
            new PackageInput("Package " + Guid.NewGuid().ToString("N")[..6], null, null, true)));
        var currency = await ReadAsync<CurrencyResponse>(await admin.PostAsJsonAsync("/api/v1/reference-data/currencies",
            new CurrencyInput(TestCurrencies.NextCode(), "Rules currency", "$", true)));
        var client = await ReadAsync<ClientResponse>(await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Member", null, null, null)));
        var subscription = await ReadAsync<SubscriptionResponse>(await coach.PostAsJsonAsync($"/api/v1/clients/{client.Id}/subscriptions",
            new SubscriptionInput(package.Id, Today.AddDays(startedDays), 1, 100, currency.Id, null, 0)));
        return new(coach, factory.CreateClientAreaClient(coachId, client.Id), client.Id, subscription.Id, currency.Id);
    }

    private async Task OverdueInvoiceAsync(Workspace x, int days)
    {
        var invoice = await ReadAsync<InvoiceResponse>(await x.Coach.PostAsJsonAsync("/api/v1/billing/invoices",
            new InvoiceInput(x.ClientId, x.SubscriptionId, x.CurrencyId, 100, DateTimeOffset.UtcNow.AddDays(1))));
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<CoachHubDbContext>().Set<Invoice>().Where(row => row.Id == invoice.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.IssuedAt, DateTimeOffset.UtcNow.AddDays(-35))
                .SetProperty(row => row.DueAt, DateTimeOffset.UtcNow.AddDays(-days)));
    }

    private async Task RunPassAsync()
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<SubscriptionScheduleService>().RunAsync(CancellationToken.None);
    }

    private static async Task<SubscriptionStatus> StatusAsync(Workspace x) =>
        (await x.Coach.GetFromJsonAsync<ClientDetailResponse>($"/api/v1/clients/{x.ClientId}"))!.Subscriptions.Single().Status;

    private static async Task<FeatureAccess> AccessAsync(Workspace x, ClientFeature feature) =>
        (await x.Portal.GetFromJsonAsync<MyAccessResponse>("/api/v1/me/access"))!.Features.Single(f => f.Feature == feature).Access;

    private static Task<SubscriptionSettingsResponse> ReadAsync(HttpResponseMessage response) => ReadAsync<SubscriptionSettingsResponse>(response);

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
