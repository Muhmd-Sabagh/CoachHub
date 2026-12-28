using System.Net;
using System.Net.Http.Json;
using CoachHub.Application.Auth;
using CoachHub.Application.Billing;
using CoachHub.Application.Clients;
using CoachHub.Application.ReferenceData;
using CoachHub.Domain.Billing;
using CoachHub.Domain.Clients;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;
using CoachHub.IntegrationTests.ReferenceData;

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

    /// <summary>
    /// A renewal nobody invoiced is not paid (QA by the gym coach, 2026-12-26), and one period never gets two invoices,
    /// also when they are created together.
    /// </summary>
    [Fact]
    public async Task Each_period_of_a_subscription_has_one_invoice()
    {
        var (coach, clientId, currency) = await ArrangeAsync();
        var package = await ReadAsync<PackageResponse>(await coach.PostAsJsonAsync("/api/v1/reference-data/packages", new PackageInput("Monthly", null, null, true)));
        var path = $"/api/v1/clients/{clientId}/subscriptions";
        // The typed renewal count is not a recorded renewal: the next one gets number 3.
        var subscription = await ReadAsync<SubscriptionResponse>(await coach.PostAsJsonAsync(path,
            new SubscriptionInput(package.Id, DateOnly.FromDateTime(DateTime.UtcNow), 1, 1800, currency, null, 2)));
        Assert.Equal((SubscriptionPaymentStatus.NoInvoice, "0"), Payment(subscription));

        Task<HttpResponseMessage> BillAsync(decimal total, int? period = null) =>
            coach.PostAsJsonAsync("/api/v1/billing/invoices", new InvoiceInput(clientId, subscription.Id, currency, total, null, period));
        async Task ExpectAsync(SubscriptionPaymentStatus status, string unbilled) => Assert.Equal((status, unbilled),
            Payment((await coach.GetFromJsonAsync<ClientDetailResponse>($"/api/v1/clients/{clientId}"))!.Subscriptions.Single()));

        // The coach's steps: sold and paid, then renewed without an invoice.
        var sale = await ReadAsync<InvoiceResponse>(await BillAsync(1800));
        Assert.Equal(0, sale.BilledPeriod);
        var salePayment = (await ReadAsync<InvoiceResponse>(await PayAsync(coach, sale.Id, 1800))).Payments.Single();
        await ExpectAsync(SubscriptionPaymentStatus.Paid, "");
        await ReadAsync<SubscriptionResponse>(await coach.PostAsJsonAsync($"{path}/{subscription.Id}/renewals", new SubscriptionRenewalInput(3, 4500, currency, null)));
        await ReadAsync<SubscriptionResponse>(await coach.PostAsJsonAsync($"{path}/{subscription.Id}/renewals", new SubscriptionRenewalInput(1, 1800, currency, null)));
        await ExpectAsync(SubscriptionPaymentStatus.PartiallyPaid, "3,4");

        // Many at once: the two open periods get one invoice each, and the rest are refused.
        var responses = await TogetherAsync(() => BillAsync(1000));
        var created = responses.Where(x => x.StatusCode == HttpStatusCode.Created).ToArray();
        Assert.Equal(2, created.Length);
        Assert.All(responses.Except(created), x => Assert.Equal(HttpStatusCode.Conflict, x.StatusCode));
        var renewals = new List<InvoiceResponse>();
        foreach (var response in created) renewals.Add(await ReadAsync<InvoiceResponse>(response));
        Assert.Equal([3, 4], renewals.Select(x => x.BilledPeriod!.Value).Order());

        // Voiding frees the period, and it can be named to bill it again, at a discount too.
        var fourth = renewals.Single(x => x.BilledPeriod == 4);
        Assert.Equal(HttpStatusCode.Conflict, (await BillAsync(900, 4)).StatusCode);
        (await coach.PostAsync($"/api/v1/billing/invoices/{fourth.Id}/void", null)).EnsureSuccessStatusCode();
        await ExpectAsync(SubscriptionPaymentStatus.PartiallyPaid, "4");
        var again = await ReadAsync<InvoiceResponse>(await BillAsync(900, 4));
        foreach (var invoice in new[] { again, renewals.Single(x => x.BilledPeriod == 3) })
            (await PayAsync(coach, invoice.Id, invoice.Total)).EnsureSuccessStatusCode();
        await ExpectAsync(SubscriptionPaymentStatus.Paid, "");

        // Paid on the wrong account: after a full refund the period takes one new invoice, and the refunded one stops counting.
        (await coach.PostAsJsonAsync($"/api/v1/billing/invoices/payments/{salePayment.Id}/refunds", new RefundInput(800, "Part"))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await BillAsync(1800, 0)).StatusCode);
        (await coach.PostAsJsonAsync($"/api/v1/billing/invoices/payments/{salePayment.Id}/refunds", new RefundInput(1000, "Rest"))).EnsureSuccessStatusCode();
        await ExpectAsync(SubscriptionPaymentStatus.PartiallyPaid, "");
        var replacements = await TogetherAsync(() => BillAsync(1800));
        var replacement = await ReadAsync<InvoiceResponse>(Assert.Single(replacements, x => x.StatusCode == HttpStatusCode.Created));
        Assert.All(replacements.Where(x => x.StatusCode != HttpStatusCode.Created), x => Assert.Equal(HttpStatusCode.Conflict, x.StatusCode));
        Assert.Equal(0, replacement.BilledPeriod);
        await ExpectAsync(SubscriptionPaymentStatus.PartiallyPaid, "");
        (await PayAsync(coach, replacement.Id, 1800)).EnsureSuccessStatusCode();
        await ExpectAsync(SubscriptionPaymentStatus.Paid, "");

        Assert.Equal(HttpStatusCode.BadRequest, (await BillAsync(900, 9)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await coach.PostAsJsonAsync("/api/v1/billing/invoices",
            new InvoiceInput(clientId, null, currency, 900, null, 1))).StatusCode);
        // Without a subscription an invoice bills no period, as before.
        Assert.Null((await InvoiceAsync(coach, clientId, currency, 50)).BilledPeriod);
    }

    private static (SubscriptionPaymentStatus, string) Payment(SubscriptionResponse subscription) =>
        (subscription.PaymentStatus, string.Join(',', subscription.UnbilledPeriods!));

    private async Task<(HttpClient Coach, Guid ClientId, Guid CurrencyId)> ArrangeAsync()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var coachId = await factory.CreateCoachAsync();
        var coach = (await factory.CreateSignedInAccountAsync(AuthRoles.Coach, coachId)).Http;
        using var admin = factory.CreateAdminClient();
        var currency = await ReadAsync<CurrencyResponse>(await admin.PostAsJsonAsync("/api/v1/reference-data/currencies",
            new CurrencyInput(TestCurrencies.NextCode(), "Billing currency", "$", true)));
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
