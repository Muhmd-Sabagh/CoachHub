using System.Net;
using System.Net.Http.Json;
using CoachHub.Application.Auth;
using CoachHub.Application.Billing;
using CoachHub.Application.Clients;
using CoachHub.Application.ReferenceData;
using CoachHub.Domain.Billing;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;

namespace CoachHub.IntegrationTests.Billing;

/// <summary>Billing requests that arrive at the same moment: nothing is lost, and the rules hold for the combined result.</summary>
public sealed class BillingConcurrencyTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    private const int Rounds = 5;
    private const int Simultaneous = 4;

    [Fact]
    public async Task Simultaneous_payments_all_count_toward_the_paid_total()
    {
        var (coach, client, currency) = await ArrangeAsync();
        for (var round = 0; round < Rounds; round++)
        {
            var invoice = await InvoiceAsync(coach, client, currency, 100);
            var responses = await TogetherAsync(() => PayAsync(coach, invoice.Id, 10));
            Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));

            var stored = await StoredAsync(coach, client, invoice.Id);
            Assert.Equal(Simultaneous, stored.Payments.Count);
            Assert.Equal(Simultaneous * 10m, stored.Paid);
            Assert.Equal(InvoiceStatus.PartiallyPaid, stored.Status);
        }
    }

    [Fact]
    public async Task Simultaneous_payments_cannot_exceed_the_invoice_total()
    {
        var (coach, client, currency) = await ArrangeAsync();
        for (var round = 0; round < Rounds; round++)
        {
            var invoice = await InvoiceAsync(coach, client, currency, 100);
            var responses = await TogetherAsync(() => PayAsync(coach, invoice.Id, 100));
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
            Assert.Equal(Simultaneous - 1, responses.Count(response => response.StatusCode == HttpStatusCode.BadRequest));

            var stored = await StoredAsync(coach, client, invoice.Id);
            Assert.Equal(100m, Assert.Single(stored.Payments).Amount);
            Assert.Equal(InvoiceStatus.Paid, stored.Status);
        }
    }

    [Fact]
    public async Task Simultaneous_refunds_cannot_exceed_the_payment()
    {
        var (coach, client, currency) = await ArrangeAsync();
        for (var round = 0; round < Rounds; round++)
        {
            var invoice = await InvoiceAsync(coach, client, currency, 100);
            Assert.True((await PayAsync(coach, invoice.Id, 100)).IsSuccessStatusCode);
            var payment = Assert.Single((await StoredAsync(coach, client, invoice.Id)).Payments);
            var responses = await TogetherAsync(() => coach.PostAsJsonAsync(
                $"/api/v1/billing/invoices/payments/{payment.Id}/refunds", new RefundInput(60, "Cancelled")));
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
            Assert.Equal(Simultaneous - 1, responses.Count(response => response.StatusCode == HttpStatusCode.BadRequest));

            var stored = await StoredAsync(coach, client, invoice.Id);
            Assert.Equal(40m, stored.Paid);
            Assert.Equal(60m, Assert.Single(Assert.Single(stored.Payments).Refunds).Amount);
        }
    }

    [Fact]
    public async Task Simultaneous_invoices_get_consecutive_numbers()
    {
        var (coach, client, currency) = await ArrangeAsync();
        for (var round = 0; round < Rounds; round++)
        {
            var responses = await TogetherAsync(() => coach.PostAsJsonAsync("/api/v1/billing/invoices",
                new InvoiceInput(client, null, currency, 50, null)));
            Assert.All(responses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
        }

        var numbers = (await ListAsync(coach, client)).Select(invoice => invoice.Number).Order().ToArray();
        Assert.Equal(
            Enumerable.Range(1, Rounds * Simultaneous).Select(number => $"INV-{DateTimeOffset.UtcNow.Year}-{number:000000}"),
            numbers);
    }

    private async Task<(HttpClient Coach, Guid ClientId, Guid CurrencyId)> ArrangeAsync()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var coachId = await factory.CreateCoachAsync();
        var coach = (await factory.CreateSignedInAccountAsync(AuthRoles.Coach, coachId)).Http;
        using var admin = factory.CreateAdminClient();
        var currency = await ReadAsync<CurrencyResponse>(await admin.PostAsJsonAsync("/api/v1/reference-data/currencies",
            new CurrencyInput("C" + tag[..4].ToUpperInvariant(), "Billing currency", "$", true)));
        var client = await ReadAsync<ClientResponse>(await coach.PostAsJsonAsync("/api/v1/clients",
            new ClientCreateInput($"Payer {tag}", null, null, null)));
        return (coach, client.Id, currency.Id);
    }

    private static Task<HttpResponseMessage[]> TogetherAsync(Func<Task<HttpResponseMessage>> send) =>
        Task.WhenAll(Enumerable.Range(0, Simultaneous).Select(_ => Task.Run(send)));

    private static Task<HttpResponseMessage> PayAsync(HttpClient coach, Guid invoiceId, decimal amount) =>
        coach.PostAsJsonAsync($"/api/v1/billing/invoices/{invoiceId}/payments", new PaymentInput(null, amount, null));

    private static async Task<InvoiceResponse> InvoiceAsync(HttpClient coach, Guid clientId, Guid currencyId, decimal total) =>
        await ReadAsync<InvoiceResponse>(await coach.PostAsJsonAsync("/api/v1/billing/invoices",
            new InvoiceInput(clientId, null, currencyId, total, null)));

    private static async Task<InvoiceResponse> StoredAsync(HttpClient coach, Guid clientId, Guid invoiceId) =>
        Assert.Single(await ListAsync(coach, clientId), invoice => invoice.Id == invoiceId);

    private static async Task<InvoiceResponse[]> ListAsync(HttpClient coach, Guid clientId) =>
        await ReadAsync<InvoiceResponse[]>(await coach.GetAsync($"/api/v1/billing/invoices?clientId={clientId}"));

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
