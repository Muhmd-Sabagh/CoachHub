using System.Net.Http.Json;
using CoachHub.Application.Auth;
using CoachHub.Application.Billing;
using CoachHub.Application.Chat;
using CoachHub.Application.Clients;
using CoachHub.Application.Common.Models;
using CoachHub.Application.Dashboards;
using CoachHub.Application.FoodTracking;
using CoachHub.Application.Progress;
using CoachHub.Application.ReferenceData;
using CoachHub.Domain.Auditing;
using CoachHub.Domain.Billing;
using CoachHub.Domain.DietPlanning;
using CoachHub.Infrastructure.Persistence;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.Calendar;

/// <summary>P24 on SQL Server: unread messages, overdue invoices per currency, and recent activity in groups.</summary>
public sealed class DashboardAttentionTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [Fact]
    public async Task Unread_messages_are_counted_until_the_coach_reads_them()
    {
        var (coach, clientId, portal) = await SetUpAsync();
        var (other, _, _) = await SetUpAsync();
        foreach (var text in new[] { "Hello", "Are you there?" })
            (await portal.PostAsJsonAsync("/api/v1/me/chat/messages", new { text, mediaIds = Array.Empty<Guid>() })).EnsureSuccessStatusCode();

        Assert.Equal(2, (await DashboardAsync(coach)).UnreadMessageCount);
        Assert.Equal(2, (await coach.GetFromJsonAsync<PagedResult<ConversationSummary>>("/api/v1/conversations"))!.Items.Sum(x => x.UnreadCount));
        Assert.Equal(0, (await DashboardAsync(other)).UnreadMessageCount);

        (await coach.PostAsJsonAsync($"/api/v1/clients/{clientId}/chat/messages", new { text = "Yes", mediaIds = Array.Empty<Guid>() })).EnsureSuccessStatusCode();
        (await coach.PostAsync($"/api/v1/clients/{clientId}/chat/read", null)).EnsureSuccessStatusCode();
        Assert.Equal(0, (await DashboardAsync(coach)).UnreadMessageCount);
    }

    [Fact]
    public async Task Overdue_invoices_are_counted_per_currency_and_match_the_billing_filter()
    {
        var (coach, clientId, _) = await SetUpAsync();
        var (other, otherClientId, _) = await SetUpAsync();
        using var admin = factory.CreateAdminClient();
        var first = await CurrencyAsync(admin, "A");
        var second = await CurrencyAsync(admin, "B");
        // An invoice cannot be issued past its due date, so these become overdue afterwards.
        var past = DateTimeOffset.UtcNow.AddHours(1);
        async Task<InvoiceResponse> InvoiceAsync(HttpClient http, Guid client, Guid currency, decimal total, DateTimeOffset? due, decimal paid = 0)
        {
            var invoice = await ReadAsync<InvoiceResponse>(await http.PostAsJsonAsync("/api/v1/billing/invoices", new InvoiceInput(client, null, currency, total, due)));
            return paid == 0 ? invoice : await ReadAsync<InvoiceResponse>(await http.PostAsJsonAsync($"/api/v1/billing/invoices/{invoice.Id}/payments", new PaymentInput(null, paid, null)));
        }
        var unpaid = await InvoiceAsync(coach, clientId, first.Id, 100, past);
        var partly = await InvoiceAsync(coach, clientId, first.Id, 300, past, 120.50m);
        var inSecond = await InvoiceAsync(coach, clientId, second.Id, 50, past);
        await InvoiceAsync(coach, clientId, first.Id, 1000, past, 1000);
        await InvoiceAsync(coach, clientId, first.Id, 1000, DateTimeOffset.UtcNow.AddDays(1));
        await InvoiceAsync(coach, clientId, first.Id, 1000, null);
        var voided = await InvoiceAsync(coach, clientId, first.Id, 1000, past);
        (await coach.PostAsync($"/api/v1/billing/invoices/{voided.Id}/void", null)).EnsureSuccessStatusCode();
        await InvoiceAsync(other, otherClientId, first.Id, 7, past);
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<CoachHubDbContext>().Set<Invoice>().IgnoreQueryFilters().Where(x => x.DueAt == past)
                .ExecuteUpdateAsync(x => x.SetProperty(invoice => invoice.DueAt, DateTimeOffset.UtcNow.AddMinutes(-1)));

        var dashboard = await DashboardAsync(coach);
        Assert.Equal(3, dashboard.OverdueInvoiceCount);
        Assert.Equal([new OverdueInvoiceLine(first.Id, first.Code, 2, 279.50m), new OverdueInvoiceLine(second.Id, second.Code, 1, 50m)], dashboard.OverdueInvoices);
        var listed = (await coach.GetFromJsonAsync<InvoiceResponse[]>("/api/v1/billing/invoices?overdue=true"))!;
        Assert.Equal(new[] { unpaid.Id, partly.Id, inSecond.Id }.Order(), listed.Select(x => x.Id).Order());
        Assert.Equal(7, (await coach.GetFromJsonAsync<InvoiceResponse[]>("/api/v1/billing/invoices"))!.Length);
        Assert.Equal((1, 7m), ((await DashboardAsync(other)).OverdueInvoiceCount, (await DashboardAsync(other)).OverdueInvoices.Single().Balance));
    }

    [Fact]
    public async Task Recent_activity_groups_what_one_client_did_on_one_day()
    {
        var (coach, clientId, portal) = await SetUpAsync();
        foreach (var name in new[] { "Koshari", "Orange", "Tea" })
            await ReadAsync<FoodLogEntryResponse>(await portal.PostAsJsonAsync("/api/v1/me/nutrition/entries",
                new FoodLogEntryInput(Today, MealType.Lunch, Custom: new CustomFoodInput(name, 100))));
        (await portal.PutAsJsonAsync($"/api/v1/me/progress/weight/{Today:yyyy-MM-dd}", new WeightInput(80, null))).EnsureSuccessStatusCode();

        // Changes that concern no client are grouped too.
        foreach (var name in new[] { "Monthly", "Quarterly" })
            await ReadAsync<PackageResponse>(await coach.PostAsJsonAsync("/api/v1/reference-data/packages", new PackageInput(name, null, null)));

        var activity = (await DashboardAsync(coach)).RecentActivity;
        var packages = Assert.Single(activity, x => x.EntityType == "Package");
        Assert.Equal((2, null), (packages.Count, packages.ClientId));
        var foods = Assert.Single(activity, x => x.EntityType == "FoodLogEntry");
        Assert.Equal((3, clientId, AuditOperation.Create), (foods.Count, foods.ClientId!.Value, foods.Operation));
        Assert.Equal(1, Assert.Single(activity, x => x.EntityType == "WeightEntry").Count);
        Assert.True(activity.Zip(activity.Skip(1)).All(x => x.First.At >= x.Second.At));
        // The trail itself keeps every change.
        Assert.Equal(3, (await coach.GetFromJsonAsync<PagedResult<Application.Auditing.AuditRecord>>($"/api/v1/audit-entries?clientId={clientId}&entityType=FoodLogEntry"))!.TotalCount);
    }

    private async Task<(HttpClient Coach, Guid ClientId, HttpClient Portal)> SetUpAsync()
    {
        var coachId = await factory.CreateCoachAsync();
        var coach = (await factory.CreateSignedInAccountAsync(AuthRoles.Coach, coachId)).Http;
        var client = await ReadAsync<ClientResponse>(await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Mona", null, null, Today)));
        return (coach, client.Id, (await factory.CreateSignedInAccountAsync(AuthRoles.Client, coachId, client.Id)).Http);
    }

    private static async Task<CurrencyResponse> CurrencyAsync(HttpClient admin, string prefix) => await ReadAsync<CurrencyResponse>(
        await admin.PostAsJsonAsync("/api/v1/reference-data/currencies", new CurrencyInput(prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(), "Overdue currency", "$", true)));

    private static async Task<CoachDashboard> DashboardAsync(HttpClient coach) => (await coach.GetFromJsonAsync<CoachDashboard>("/api/v1/dashboard/coach"))!;

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
