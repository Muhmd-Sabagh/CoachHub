using System.Net;
using System.Net.Http.Json;
using CoachHub.Application.Billing;
using CoachHub.Application.Clients;
using CoachHub.Application.Common.Models;
using CoachHub.Application.ReferenceData;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;

namespace CoachHub.IntegrationTests.ReferenceData;

/// <summary>P24 on SQL Server: a package's default price, currency and duration.</summary>
public sealed class PackageDefaultsTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    private const string Packages = "/api/v1/reference-data/packages";
    private const string Currencies = "/api/v1/reference-data/currencies";

    [Fact]
    public async Task Defaults_are_saved_changed_and_cleared_without_touching_a_sale()
    {
        using var admin = factory.CreateAdminClient();
        var coach = factory.CreateCoachClient(await factory.CreateCoachAsync());
        var currency = await CurrencyAsync(admin);
        var package = await ReadAsync<PackageResponse>(await coach.PostAsJsonAsync(Packages, Input(1200.50m, currency, 3)));
        Assert.Equal((1200.50m, currency, 3), (package.DefaultPrice!.Value, package.DefaultCurrencyId!.Value, package.DefaultDurationMonths!.Value));
        Assert.NotNull(package.DefaultCurrencyCode);
        Assert.Equal(package, Assert.Single((await coach.GetFromJsonAsync<PagedResult<PackageResponse>>(Packages))!.Items));

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var client = await ReadAsync<ClientResponse>(await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Buyer", null, null, today)));
        await ReadAsync<SubscriptionResponse>(await coach.PostAsJsonAsync($"/api/v1/clients/{client.Id}/subscriptions",
            new SubscriptionInput(package.Id, today, 3, 1200.50m, currency, null, 0)));

        var other = await CurrencyAsync(admin);
        var changed = await ReadAsync<PackageResponse>(await coach.PutAsJsonAsync($"{Packages}/{package.Id}", Input(900, other, 1)));
        Assert.Equal((900m, other, 1), (changed.DefaultPrice!.Value, changed.DefaultCurrencyId!.Value, changed.DefaultDurationMonths!.Value));
        Assert.NotEqual(package.DefaultCurrencyCode, changed.DefaultCurrencyCode);
        var sale = (await coach.GetFromJsonAsync<ClientDetailResponse>($"/api/v1/clients/{client.Id}"))!.Subscriptions.Single();
        Assert.Equal((1200.50m, currency, 3), (sale.Price, sale.CurrencyId, sale.DurationMonths));

        // All optional, also the duration alone.
        var cleared = await ReadAsync<PackageResponse>(await coach.PutAsJsonAsync($"{Packages}/{package.Id}", Input(null, null, 6)));
        Assert.Equal((null, null, null, 6), (cleared.DefaultPrice, cleared.DefaultCurrencyId, cleared.DefaultCurrencyCode, cleared.DefaultDurationMonths!.Value));

        // Another coach neither sees nor changes them.
        var stranger = factory.CreateCoachClient(await factory.CreateCoachAsync());
        Assert.Empty((await stranger.GetFromJsonAsync<PagedResult<PackageResponse>>(Packages))!.Items);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PutAsJsonAsync($"{Packages}/{package.Id}", Input(1, other, 1))).StatusCode);
    }

    [Fact]
    public async Task An_unknown_currency_is_refused_and_a_used_one_cannot_be_deleted()
    {
        using var admin = factory.CreateAdminClient();
        var coach = factory.CreateCoachClient(await factory.CreateCoachAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await coach.PostAsJsonAsync(Packages, Input(10, Guid.NewGuid(), 1))).StatusCode);

        var ofPackage = await CurrencyAsync(admin);
        var package = await ReadAsync<PackageResponse>(await coach.PostAsJsonAsync(Packages, Input(10, ofPackage, 1)));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"{Currencies}/{ofPackage}")).StatusCode);
        (await coach.DeleteAsync($"{Packages}/{package.Id}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{Currencies}/{ofPackage}")).StatusCode);

        // An invoice without a subscription keeps its currency too; this answered 500.
        var ofInvoice = await CurrencyAsync(admin);
        var client = await ReadAsync<ClientResponse>(await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Buyer", null, null, new DateOnly(2026, 1, 1))));
        await ReadAsync<InvoiceResponse>(await coach.PostAsJsonAsync("/api/v1/billing/invoices", new InvoiceInput(client.Id, null, ofInvoice, 100, null)));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"{Currencies}/{ofInvoice}")).StatusCode);
    }

    private static PackageInput Input(decimal? price, Guid? currency, int? months) =>
        new("Premium", null, null, DefaultPrice: price, DefaultCurrencyId: currency, DefaultDurationMonths: months);

    private static async Task<Guid> CurrencyAsync(HttpClient admin) => (await ReadAsync<CurrencyResponse>(
        await admin.PostAsJsonAsync(Currencies, new CurrencyInput("P" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(), "Package currency", "$", true)))).Id;

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
