using System.Net;
using System.Net.Http.Json;
using CoachHub.Application.Billing;
using CoachHub.Application.Clients;
using CoachHub.Application.Common.Models;
using CoachHub.Application.Communications;
using CoachHub.Application.Notifications;
using CoachHub.Application.PlanDelivery;
using CoachHub.Application.ReferenceData;
using CoachHub.Application.WorkoutPlanning;
using CoachHub.Domain.Communications;
using CoachHub.Domain.PlanDelivery;
using CoachHub.Infrastructure.Persistence;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;
using CoachHub.IntegrationTests.ReferenceData;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.Clients;

/// <summary>A refused change explains itself (400 or 409, never 500) and leaves nothing half done.</summary>
public sealed class RefusedChangeTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    private readonly string _tag = Guid.NewGuid().ToString("N")[..6];

    [Fact]
    public async Task An_email_of_another_account_changes_neither_the_client_nor_the_login()
    {
        var coach = await factory.CreateCoachClientAsync();
        var taken = $"taken.{_tag}@coachhub.test";
        await CreateClientAsync(coach, "First", taken, invite: true);

        // Creating with an invitation: no client is left behind.
        var refused = await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Duplicate " + _tag, null, taken, null, Invite: true));
        await ConflictAsync(refused, "Another account already uses this email address.");
        Assert.Equal(0, (await coach.GetFromJsonAsync<PagedResult<ClientResponse>>($"/api/v1/clients?searchTerm=Duplicate%20{_tag}"))!.TotalCount);

        // Changing it: the client keeps the email the login has.
        var own = $"own.{_tag}@coachhub.test";
        var other = await CreateClientAsync(coach, "Other", own, invite: true);
        await ConflictAsync(await coach.PutAsJsonAsync($"/api/v1/clients/{other.Id}", new ClientUpdateInput("Renamed", null, taken, true)),
            "Another account already uses this email address.");
        var detail = (await coach.GetFromJsonAsync<ClientDetailResponse>($"/api/v1/clients/{other.Id}"))!;
        Assert.Equal(("Other", own, own), (detail.Client.Name, detail.Client.Email, detail.Account.Email));

        var free = $"free.{_tag}@coachhub.test";
        (await coach.PutAsJsonAsync($"/api/v1/clients/{other.Id}", new ClientUpdateInput("Renamed", null, free, true))).EnsureSuccessStatusCode();
        detail = (await coach.GetFromJsonAsync<ClientDetailResponse>($"/api/v1/clients/{other.Id}"))!;
        Assert.Equal((free, free), (detail.Client.Email, detail.Account.Email));
    }

    [Fact]
    public async Task Delivered_plans_and_invoices_protect_the_client_and_the_subscription()
    {
        var coach = await factory.CreateCoachClientAsync();
        var client = await CreateClientAsync(coach, "Delivered " + _tag, $"delivered.{_tag}@coachhub.test");
        var plan = await ReadAsync<WorkoutPlanResponse>(await coach.PostAsJsonAsync("/api/v1/workout-plans",
            new WorkoutPlanInput("Strength", "القوة", client.Id, [], [new(Guid.NewGuid(), "Rest", null, null, null, 0, [])])));
        await ReadAsync<DeliveredPlanResponse>(await coach.PostAsJsonAsync("/api/v1/plan-deliveries",
            new DeliveredPlanInput(client.Id, DeliveredPlanType.Workout, plan.Id, null, null, "ar", DeliveryChannel.Email, client.Email)));

        // The announcement is in the language of the plan, not of the coach, and links to the client's plan screen.
        using (var scope = factory.Services.CreateScope())
        {
            var link = scope.ServiceProvider.GetRequiredService<IAppLinks>().Absolute("/app/training");
            Assert.StartsWith("https://", link);
            var mail = await scope.ServiceProvider.GetRequiredService<CoachHubDbContext>().Set<Notification>().AsNoTracking()
                .SingleAsync(x => x.Recipient == client.Email);
            Assert.Equal(("خطة تمارينك", $"خطة تمارينك القوة جاهزة.\n\nسجّل الدخول لفتح الخطة:\n{link}"), (mail.Subject, mail.Body));
        }
        await ConflictAsync(await coach.DeleteAsync($"/api/v1/clients/{client.Id}"),
            "A client with invoices, renewals, delivered plans, or another coach's subscriptions cannot be deleted. Deactivate the client instead.");

        var (currency, package) = await CommerceAsync(coach);
        var subscription = await ReadAsync<SubscriptionResponse>(await SubscribeAsync(coach, client.Id, package, currency, "2026-01-01", 100));
        await ReadAsync<InvoiceResponse>(await coach.PostAsJsonAsync("/api/v1/billing/invoices", new InvoiceInput(client.Id, subscription.Id, currency, 100, null)));
        await ConflictAsync(await coach.DeleteAsync($"/api/v1/clients/{client.Id}/subscriptions/{subscription.Id}"), "A subscription with invoices cannot be deleted.");
    }

    [Fact]
    public async Task Impossible_values_are_refused_by_field()
    {
        var coach = await factory.CreateCoachClientAsync();
        var client = await CreateClientAsync(coach, "Values " + _tag, null);
        var (currency, package) = await CommerceAsync(coach);
        await InvalidAsync(await SubscribeAsync(coach, client.Id, package, currency, "9999-01-01", 100), "startDate");
        await InvalidAsync(await SubscribeAsync(coach, client.Id, package, currency, "2026-01-01", 10.005m), "price");

        await InvalidAsync(await NotifyAsync(coach, client.Id, "a@coachhub.test", ""), "subject");
        await InvalidAsync(await NotifyAsync(coach, client.Id, "not an address", "Hello"), "recipient");

        // A page far past the end is empty.
        foreach (var list in new[] { "clients", "check-ins" })
        {
            var response = await coach.GetAsync($"/api/v1/{list}?pageNumber={int.MaxValue}&pageSize=100");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Theory]
    [InlineData("body")]
    [InlineData("lifestyle")]
    [InlineData("adherence")]
    [InlineData("dashboard")]
    public async Task A_missing_period_is_refused(string view)
    {
        var coach = await factory.CreateCoachClientAsync();
        var client = await CreateClientAsync(coach, "Period " + _tag, null);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/clients/{client.Id}/progress/{view}?from=2026-12-01");
        request.Headers.AcceptLanguage.ParseAdd("ar");

        var response = await coach.SendAsync(request);

        await InvalidAsync(response, "to", "هذه القيمة مطلوبة.");
    }

    private static Task<HttpResponseMessage> SubscribeAsync(HttpClient coach, Guid clientId, Guid packageId, Guid currencyId, string startDate, decimal price) =>
        coach.PostAsJsonAsync($"/api/v1/clients/{clientId}/subscriptions",
            new { packageId, startDate, durationMonths = 24, price, currencyId, renewalCount = 0 });

    private static Task<HttpResponseMessage> NotifyAsync(HttpClient coach, Guid clientId, string recipient, string subject) =>
        coach.PostAsJsonAsync("/api/v1/notifications", new NotificationInput(clientId, NotificationChannel.Email, recipient, subject, "Text", null));

    private async Task<(Guid Currency, Guid Package)> CommerceAsync(HttpClient coach)
    {
        using var admin = factory.CreateAdminClient();
        var currency = await ReadAsync<CurrencyResponse>(await admin.PostAsJsonAsync("/api/v1/reference-data/currencies",
            new CurrencyInput(TestCurrencies.NextCode(), "Currency", "$", true)));
        var package = await ReadAsync<Created>(await coach.PostAsJsonAsync("/api/v1/reference-data/packages", new { nameEn = "Package " + _tag, isActive = true }));
        return (currency.Id, package.Id);
    }

    private static async Task<ClientResponse> CreateClientAsync(HttpClient coach, string name, string? email, bool invite = false) =>
        await ReadAsync<ClientResponse>(await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput(name, null, email, null, Invite: invite)));

    private static async Task ConflictAsync(HttpResponseMessage response, string detail)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(detail, (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
    }

    private static async Task InvalidAsync(HttpResponseMessage response, string field, string? message = null)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors;
        Assert.Contains(field, errors.Keys);
        if (message is not null) Assert.Equal([message], errors[field]);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private sealed record Created(Guid Id);
}
