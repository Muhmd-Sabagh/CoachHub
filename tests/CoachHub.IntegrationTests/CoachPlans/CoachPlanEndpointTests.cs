using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using CoachHub.Application.Auth;
using CoachHub.Application.Clients;
using CoachHub.Application.Coaches;
using CoachHub.Application.CoachPlans;
using CoachHub.Application.Common.Models;
using CoachHub.Application.Dashboards;
using CoachHub.Application.Notifications;
using CoachHub.Application.ReferenceData;
using CoachHub.Domain.CoachPlans;
using CoachHub.Domain.Communications;
using CoachHub.Domain.Settings;
using CoachHub.Infrastructure.Persistence;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;
using CoachHub.IntegrationTests.ReferenceData;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.CoachPlans;

/// <summary>
/// P26 on SQL Server: the administrator invites coaches, sells them plans and records what they paid; limits, the days
/// of grace and read-only workspaces for the coach and their clients.
/// </summary>
public sealed partial class CoachPlanEndpointTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [Fact]
    public async Task An_invited_coach_starts_a_trial_and_chooses_their_own_password()
    {
        var admin = factory.CreateAdminClient();
        var plan = await PlanAsync(admin);
        var email = $"new.{Guid.NewGuid():N}@example.test";

        var coach = await ReadAsync<CoachResponse>(await admin.PostAsJsonAsync("/api/v1/admin/coaches",
            new CoachCreateInput("New coach", email, null, plan.Id, 14)));
        Assert.Equal((true, CoachPlanStatus.Trial, plan.NameEn, Today.AddDays(14)),
            (coach.InvitationPending, coach.PlanStatus, coach.PlanNameEn, coach.PlanEndsOn));
        // One account per email, also against a user name.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/v1/admin/coaches", new CoachCreateInput("Twin", email, null))).StatusCode);

        (await admin.PostAsync($"/api/v1/admin/coaches/{coach.Id}/invite", null)).EnsureSuccessStatusCode();
        var links = await InvitationsAsync(email);
        Assert.Equal(2, links.Length);
        using var anonymous = factory.CreateClient();
        var accept = await anonymous.PostAsJsonAsync("/api/v1/auth/password-reset/complete",
            new PasswordResetInput(email, links[^1], "Coach-Password!123"));
        Assert.Equal(HttpStatusCode.NoContent, accept.StatusCode);
        var login = await anonymous.PostAsJsonAsync("/api/v1/auth/login", new { login = email, password = "Coach-Password!123" });
        Assert.Equal(coach.Id, (await ReadAsync<Application.Auth.Login.LoginResult>(login)).CoachId);

        Assert.False((await ReadAsync<CoachResponse>(await admin.GetAsync($"/api/v1/admin/coaches/{coach.Id}"))).InvitationPending);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/v1/admin/coaches/{coach.Id}/invite", null)).StatusCode);
    }

    [Fact]
    public async Task Payments_extend_the_plan_count_as_revenue_and_can_be_voided()
    {
        var admin = factory.CreateAdminClient();
        var plan = await PlanAsync(admin);
        var coachId = await factory.CreateCoachAsync();
        var path = $"/api/v1/admin/coaches/{coachId}/plan";
        Assert.Equal(CoachPlanStatus.None, (await admin.GetFromJsonAsync<CoachPlanResponse>(path))!.Status);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync($"{path}/payments", new CoachPaymentInput(500, Today, 1, null))).StatusCode);

        // A price of the coach's own, on the plan's name.
        var due = await ReadAsync<CoachPlanResponse>(await admin.PutAsJsonAsync(path, Terms(plan, Today) with { Price = 450 }));
        Assert.Equal((CoachPlanStatus.PastDue, 450m, Today.AddDays(7)), (due.Status, due.Subscription!.Price, due.Subscription.ReadOnlyFrom));

        var paid = await ReadAsync<CoachPlanResponse>(await admin.PostAsJsonAsync($"{path}/payments", new CoachPaymentInput(450, Today, 1, "TR-9")));
        Assert.Equal((CoachPlanStatus.Active, Today.AddMonths(1)), (paid.Status, paid.Subscription!.EndsOn));
        Assert.Equal(450m, await RevenueAsync(admin, plan.CurrencyCode));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"{path}/payments", new CoachPaymentInput(450, Today.AddDays(2), 1, null))).StatusCode);

        // The coach sees their own plan and payments, and changes nothing; another coach sees neither.
        var coach = factory.CreateCoachClient(coachId);
        Assert.Equal("TR-9", Assert.Single((await coach.GetFromJsonAsync<CoachPlanResponse>("/api/v1/me/plan"))!.Payments).Reference);
        Assert.Equal(HttpStatusCode.Forbidden, (await coach.PostAsJsonAsync($"{path}/payments", new CoachPaymentInput(1, Today, 1, null))).StatusCode);
        var other = (await (await factory.CreateCoachClientAsync()).GetFromJsonAsync<CoachPlanResponse>("/api/v1/me/plan"))!;
        Assert.True(other is { Status: CoachPlanStatus.None, Subscription: null, Payments.Count: 0 });

        var paymentId = paid.Payments.Single().Id;
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"{path}/payments/{paymentId}/void", new VoidCoachPaymentInput(" "))).StatusCode);
        var voided = await ReadAsync<CoachPlanResponse>(await admin.PostAsJsonAsync($"{path}/payments/{paymentId}/void", new VoidCoachPaymentInput("Wrong coach")));
        Assert.Equal((CoachPlanStatus.PastDue, Today), (voided.Status, voided.Subscription!.EndsOn));
        Assert.Equal("Wrong coach", voided.Payments.Single().VoidReason);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync($"{path}/payments/{paymentId}/void", new VoidCoachPaymentInput("Again"))).StatusCode);
        Assert.Equal(0m, await RevenueAsync(admin, plan.CurrencyCode));

        // The currency is in use now.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/v1/reference-data/currencies/{plan.CurrencyId}")).StatusCode);
    }

    [Fact]
    public async Task Statuses_agree_in_code_and_sql_on_the_edges_of_the_grace_period()
    {
        var admin = factory.CreateAdminClient();
        var plan = await PlanAsync(admin);
        var tag = Guid.NewGuid().ToString("N")[..8];
        var expected = new Dictionary<Guid, CoachPlanStatus>
        {
            [await CoachAsync(plan.Id, Today.AddDays(1), tag)] = CoachPlanStatus.Active,
            [await CoachAsync(plan.Id, Today, tag)] = CoachPlanStatus.PastDue,
            [await CoachAsync(plan.Id, Today.AddDays(-6), tag)] = CoachPlanStatus.PastDue,
            [await CoachAsync(plan.Id, Today.AddDays(-7), tag)] = CoachPlanStatus.Ended,
            [await CoachAsync(plan.Id, Today.AddDays(5), tag, trial: true)] = CoachPlanStatus.Trial,
            [await CoachAsync(plan.Id, Today.AddDays(5), tag, active: false)] = CoachPlanStatus.Suspended,
            [await factory.CreateCoachAsync($"Coach {tag}")] = CoachPlanStatus.None,
        };

        var all = (await admin.GetFromJsonAsync<PagedResult<CoachResponse>>($"/api/v1/admin/coaches?searchTerm={tag}&pageSize=50"))!;
        Assert.Equal(expected, all.Items.ToDictionary(x => x.Id, x => x.PlanStatus));
        foreach (var status in Enum.GetValues<CoachPlanStatus>())
        {
            var listed = (await admin.GetFromJsonAsync<PagedResult<CoachResponse>>($"/api/v1/admin/coaches?planStatus={status}&searchTerm={tag}&pageSize=50"))!;
            Assert.Equal(expected.Where(x => x.Value == status).Select(x => x.Key).Order(), listed.Items.Select(x => x.Id).Order());
        }
        var dashboard = (await admin.GetFromJsonAsync<AdminDashboard>("/api/v1/dashboard/admin"))!;
        Assert.True(dashboard.Plans.Single(x => x.Status == CoachPlanStatus.PastDue).Count >= 2);
        Assert.True(dashboard.PlansEndingSoon >= 2);
        Assert.Contains("Ended", await admin.GetStringAsync($"/api/v1/admin/coaches/export?searchTerm={tag}"));
    }

    [Fact]
    public async Task When_the_grace_is_over_the_coach_and_their_clients_can_read_but_not_write()
    {
        var plan = await PlanAsync(factory.CreateAdminClient());
        var graceId = await CoachAsync(plan.Id, Today.AddDays(-6));
        var endedId = await CoachAsync(plan.Id, Today.AddDays(-7));
        foreach (var (coachId, open) in new[] { (graceId, true), (endedId, false) })
        {
            var clientId = await ClientAsync(coachId);
            var coach = factory.CreateCoachClient(coachId);
            var write = await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("New", null, null, null));
            Assert.Equal(open ? HttpStatusCode.Created : HttpStatusCode.Forbidden, write.StatusCode);
            if (!open) Assert.Contains("access.workspaceReadOnly", await write.Content.ReadAsStringAsync());
            // A policy the coach shares with administrators, and reading.
            var food = await coach.PostAsJsonAsync("/api/v1/nutrition/foods", new { });
            Assert.Equal(open ? HttpStatusCode.BadRequest : HttpStatusCode.Forbidden, food.StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await coach.GetAsync($"/api/v1/clients/{clientId}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await coach.GetAsync("/api/v1/me/plan")).StatusCode);

            await AssertClientAsync(coachId, clientId, open);
        }
    }

    [Fact]
    public async Task Clients_of_a_switched_off_coach_keep_reading()
    {
        var admin = factory.CreateAdminClient();
        var coachId = await factory.CreateCoachAsync("Switched off");
        var clientId = await ClientAsync(coachId);
        await AssertClientAsync(coachId, clientId, open: true);

        (await admin.PutAsJsonAsync($"/api/v1/admin/coaches/{coachId}", new CoachUpdateInput("Switched off", false))).EnsureSuccessStatusCode();

        await AssertClientAsync(coachId, clientId, open: false);
    }

    [Fact]
    public async Task At_the_client_limit_nobody_is_added_or_brought_back()
    {
        var admin = factory.CreateAdminClient();
        var plan = await PlanAsync(admin, clients: 1);
        var coachId = await CoachAsync(plan.Id, Today.AddDays(30));
        var coach = factory.CreateCoachClient(coachId);
        var first = await ReadAsync<ClientResponse>(await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("First", null, null, null)));

        var refused = await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Second", null, null, null));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("1 active clients", await refused.Content.ReadAsStringAsync());

        // Existing clients keep working at the limit; switching one off makes room, and bringing it back needs room.
        (await coach.PutAsJsonAsync($"/api/v1/clients/{first.Id}", new ClientUpdateInput("First renamed", null, null, true))).EnsureSuccessStatusCode();
        (await coach.PutAsJsonAsync($"/api/v1/clients/{first.Id}", new ClientUpdateInput("First", null, null, false))).EnsureSuccessStatusCode();
        (await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Second", null, null, null))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await coach.PutAsJsonAsync($"/api/v1/clients/{first.Id}", new ClientUpdateInput("First", null, null, true))).StatusCode);
        Assert.Equal(1, (await coach.GetFromJsonAsync<CoachPlanResponse>("/api/v1/me/plan"))!.Usage.ActiveClients);
    }

    [Fact]
    public async Task At_the_storage_limit_no_file_is_added_by_the_coach_or_a_client()
    {
        var plan = await PlanAsync(factory.CreateAdminClient(), storage: 0.01m);
        var coachId = await CoachAsync(plan.Id, Today.AddDays(30));
        var clientId = await ClientAsync(coachId);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoachHubDbContext>();
            db.Add(Domain.Media.MediaAsset.Create($"full-{Guid.NewGuid():N}", "full.pdf", "application/pdf", (long)(0.01 * 1024 * 1024 * 1024),
                DateTimeOffset.UtcNow, coachId, clientId, null));
            await db.SaveChangesAsync();
        }

        var refused = await UploadAsync(factory.CreateCoachClient(coachId), $"/api/v1/clients/{clientId}/files");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("0.01 GB", await refused.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_coach_hears_once_about_each_step_and_read_only_clients_get_no_check_in_reminders()
    {
        var plan = await PlanAsync(factory.CreateAdminClient());
        var ending = await factory.CreateSignedInAccountAsync(AuthRoles.Coach, await CoachAsync(plan.Id, Today.AddDays(7)));
        var later = await factory.CreateSignedInAccountAsync(AuthRoles.Coach, await CoachAsync(plan.Id, Today.AddDays(8)));
        var due = await factory.CreateSignedInAccountAsync(AuthRoles.Coach, await CoachAsync(plan.Id, Today));
        var ended = await factory.CreateSignedInAccountAsync(AuthRoles.Coach, await CoachAsync(plan.Id, Today.AddDays(-7)));
        for (var pass = 0; pass < 2; pass++)
        {
            using var scope = factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<EventNotificationScanner>().ScanAsync(CancellationToken.None);
        }

        Assert.Equal(NotificationEvent.PlatformPlanEnding, Assert.Single(await InboxAsync(ending.Http)).Event);
        Assert.Empty(await InboxAsync(later.Http));
        var notice = Assert.Single(await InboxAsync(due.Http));
        Assert.Equal((NotificationEvent.PlatformPlanEnded, "Your platform plan is due"), (notice.Event, notice.Title));
        Assert.Contains(plan.NameEn, notice.Body);
        Assert.Equal("Your workspace is read-only", Assert.Single(await InboxAsync(ended.Http)).Title);
    }

    [Fact]
    public async Task Simultaneous_payments_never_lose_a_period()
    {
        var admin = factory.CreateAdminClient();
        var plan = await PlanAsync(admin);
        var coachId = await CoachAsync(plan.Id, Today);
        var path = $"/api/v1/admin/coaches/{coachId}/plan";

        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            admin.PostAsJsonAsync($"{path}/payments", new CoachPaymentInput(500, Today, 1, null))));

        Assert.All(answers, x => Assert.True(x.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, x.StatusCode.ToString()));
        var saved = (await admin.GetFromJsonAsync<CoachPlanResponse>(path))!;
        Assert.Equal(answers.Count(x => x.IsSuccessStatusCode), saved.Payments.Count);
        Assert.Equal(saved.Payments.Max(x => x.PeriodEnd), saved.Subscription!.EndsOn);
        Assert.Equal(saved.Payments.Count, saved.Payments.Select(x => x.PeriodStart).Distinct().Count());
    }

    [Fact]
    public async Task Plans_are_checked_and_a_plan_no_longer_sold_cannot_be_given()
    {
        var admin = factory.CreateAdminClient();
        var plan = await PlanAsync(admin);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/v1/admin/plans", Input(plan))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/v1/admin/plans", Input(plan) with { NameEn = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/v1/admin/plans", Input(plan) with { NameEn = "X" + plan.NameEn, CurrencyId = Guid.NewGuid() })).StatusCode);

        var coachId = await CoachAsync(plan.Id, Today.AddDays(9));
        (await admin.PutAsJsonAsync($"/api/v1/admin/plans/{plan.Id}", Input(plan) with { IsActive = false, Price = 999 })).EnsureSuccessStatusCode();

        // The coach keeps the plan and its price; nobody else gets it.
        var kept = await ReadAsync<CoachPlanResponse>(await admin.PutAsJsonAsync($"/api/v1/admin/coaches/{coachId}/plan", Terms(plan, Today.AddDays(20))));
        Assert.Equal((500m, Today.AddDays(20)), (kept.Subscription!.Price, kept.Subscription.EndsOn));
        var other = await factory.CreateCoachAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/v1/admin/coaches/{other}/plan", Terms(plan, Today))).StatusCode);
        Assert.Equal(1, (await admin.GetFromJsonAsync<PlatformPlanResponse[]>("/api/v1/admin/plans"))!.Single(x => x.Id == plan.Id).CoachCount);
    }

    private async Task AssertClientAsync(Guid coachId, Guid clientId, bool open)
    {
        var client = factory.CreateClientAreaClient(coachId, clientId);
        var access = (await client.GetFromJsonAsync<MyAccessResponse>("/api/v1/me/access"))!;
        Assert.Equal(!open, access.CoachReadOnly);
        if (!open) Assert.DoesNotContain(access.Features, x => x.Access == FeatureAccess.Full);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/me/chat")).StatusCode);
        var write = await client.PostAsJsonAsync("/api/v1/me/chat/messages", new { text = "Hello" });
        if (open) Assert.True(write.IsSuccessStatusCode, await write.Content.ReadAsStringAsync());
        else
        {
            Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
            Assert.Contains("access.coachReadOnly", await write.Content.ReadAsStringAsync());
        }
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient http, string path)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent("%PDF-1.4\n%%EOF"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "one.pdf");
        return await http.PostAsync(path, form);
    }

    private static async Task<decimal> RevenueAsync(HttpClient admin, string currency) =>
        (await admin.GetFromJsonAsync<AdminDashboard>("/api/v1/dashboard/admin"))!.Revenue.SingleOrDefault(x => x.CurrencyCode == currency)?.Amount ?? 0;

    private static async Task<IReadOnlyList<InboxItem>> InboxAsync(HttpClient http) =>
        (await http.GetFromJsonAsync<PagedResult<InboxItem>>("/api/v1/inbox?pageSize=50"))!.Items;

    private static CoachSubscriptionInput Terms(PlatformPlanResponse plan, DateOnly endsOn) => new(
        plan.Id, plan.Price, plan.CurrencyId, plan.BillingMonths, plan.MaxActiveClients, plan.StorageGigabytes, false, endsOn);

    private static PlatformPlanInput Input(PlatformPlanResponse plan) => new(
        plan.NameEn, plan.NameAr, plan.Price, plan.CurrencyId, plan.BillingMonths, plan.MaxActiveClients, plan.StorageGigabytes, true);

    private static async Task<PlatformPlanResponse> PlanAsync(HttpClient admin, int? clients = null, decimal? storage = null)
    {
        var currency = await ReadAsync<CurrencyResponse>(await admin.PostAsJsonAsync("/api/v1/reference-data/currencies",
            new CurrencyInput(TestCurrencies.NextCode(), "Plan currency", null)));
        return await ReadAsync<PlatformPlanResponse>(await admin.PostAsJsonAsync("/api/v1/admin/plans",
            new PlatformPlanInput("Plan " + Guid.NewGuid().ToString("N")[..8], "باقة", 500, currency.Id, 1, clients, storage, true)));
    }

    /// <summary>A coach whose plan ends on a day, which may be past: saved directly, as if sold two months ago.</summary>
    private async Task<Guid> CoachAsync(Guid planId, DateOnly endsOn, string tag = "", bool trial = false, bool active = true)
    {
        var coachId = await factory.CreateCoachAsync($"Coach {tag} {Guid.NewGuid():N}"[..30]);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoachHubDbContext>();
        var plan = await db.Set<PlatformPlan>().SingleAsync(x => x.Id == planId);
        var subscription = CoachSubscription.Start(coachId, plan, 0, Today.AddMonths(-2));
        subscription.Change(plan, plan.Terms, trial, endsOn);
        db.Add(subscription);
        if (!active) (await db.Set<Domain.Coaches.Coach>().SingleAsync(x => x.Id == coachId)).Update("Off " + tag, false);
        await db.SaveChangesAsync();
        return coachId;
    }

    private async Task<Guid> ClientAsync(Guid coachId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoachHubDbContext>();
        var client = Domain.Clients.Client.Create(coachId, "Reader", null, null, Today);
        db.Add(client);
        await db.SaveChangesAsync();
        return client.Id;
    }

    private async Task<string[]> InvitationsAsync(string email)
    {
        using var scope = factory.Services.CreateScope();
        var bodies = await scope.ServiceProvider.GetRequiredService<CoachHubDbContext>().Set<Notification>()
            .Where(x => x.Recipient == email).OrderBy(x => x.ScheduledAt).Select(x => x.Body).ToArrayAsync();
        return bodies.Select(x => Uri.UnescapeDataString(InvitationToken().Match(x).Groups["token"].Value)).ToArray();
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    [GeneratedRegex(@"token=(?<token>[^&\s]+)&invite=coach")]
    private static partial Regex InvitationToken();
}
