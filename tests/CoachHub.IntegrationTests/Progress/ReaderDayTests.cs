using System.Net.Http.Json;
using CoachHub.API.Common.Localization;
using CoachHub.Application.Auth;
using CoachHub.Application.Clients;
using CoachHub.Application.Dashboards;
using CoachHub.Application.FoodTracking;
using CoachHub.Application.Progress;
using CoachHub.Application.ReferenceData;
using CoachHub.Domain.Auditing;
using CoachHub.Domain.Auth;
using CoachHub.Domain.Clients;
using CoachHub.Domain.DietPlanning;
using CoachHub.Infrastructure.Persistence;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;
using CoachHub.IntegrationTests.ReferenceData;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.Progress;

/// <summary>
/// At 22:50 UTC it is already 00:50 of the next day in Cairo. The server's "today" follows the reader's offset, so what
/// a client writes just after midnight shows at once and a subscription that starts that day is active.
/// </summary>
public sealed class ReaderDayTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    private static readonly DateOnly UtcDay = DateOnly.FromDateTime(DateTime.UtcNow);
    private static readonly DateOnly CairoDay = UtcDay.AddDays(1);

    [Fact]
    public async Task Entries_made_after_midnight_show_and_count_at_once()
    {
        await using var night = Night();
        var coachId = await night.CreateCoachAsync();
        var coach = InCairo((await night.CreateSignedInAccountAsync(AuthRoles.Coach, coachId)).Http);
        // The join date left out is the reader's day too.
        var client = await ReadAsync<ClientResponse>(await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Night client", null, null, null)));
        Assert.Equal(CairoDay, client.JoinDate);
        var portal = InCairo((await night.CreateSignedInAccountAsync(AuthRoles.Client, coachId, client.Id)).Http);

        (await portal.PutAsJsonAsync($"/api/v1/me/progress/steps/{CairoDay:yyyy-MM-dd}", new StepsInput(9000))).EnsureSuccessStatusCode();
        (await portal.PostAsJsonAsync("/api/v1/me/progress/water", new WaterInput(CairoDay, 500))).EnsureSuccessStatusCode();
        (await portal.PostAsJsonAsync("/api/v1/me/nutrition/entries", new FoodLogEntryInput(CairoDay, MealType.Breakfast,
            Custom: new CustomFoodInput("Late snack", 300)))).EnsureSuccessStatusCode();

        var range = $"from={UtcDay.AddDays(-5):yyyy-MM-dd}&to={CairoDay:yyyy-MM-dd}";
        var lifestyle = (await portal.GetFromJsonAsync<LifestyleResponse>($"/api/v1/me/progress/lifestyle?{range}"))!;
        var today = lifestyle.Days.Single(x => x.Date == CairoDay);
        Assert.Equal((9000, 500), (today.Steps!.Steps, today.WaterMl));

        // The client joined today: the days before are not missed days.
        var analytics = (await coach.GetFromJsonAsync<NutritionAnalyticsResponse>($"/api/v1/clients/{client.Id}/nutrition/analytics?{range}"))!;
        Assert.Equal((1, 1), (analytics.Summary.Days, analytics.Summary.LoggedDays));
        Assert.Equal(CairoDay, Assert.Single(analytics.Days).Date);
        Assert.Single(analytics.Weeks);

        // Without the offset the server knows only the UTC day.
        portal.DefaultRequestHeaders.Remove(ReaderTimeProvider.Header);
        lifestyle = (await portal.GetFromJsonAsync<LifestyleResponse>($"/api/v1/me/progress/lifestyle?{range}"))!;
        Assert.DoesNotContain(lifestyle.Days, x => x.Date == CairoDay);
    }

    [Fact]
    public async Task A_subscription_sold_after_midnight_is_active()
    {
        await using var night = Night();
        var coach = InCairo((await night.CreateSignedInAccountAsync(AuthRoles.Coach, await night.CreateCoachAsync())).Http);
        using var admin = night.CreateAdminClient();
        var package = await ReadAsync<PackageResponse>(await coach.PostAsJsonAsync("/api/v1/reference-data/packages", new PackageInput("Night", null, null, true)));
        var currency = await ReadAsync<CurrencyResponse>(await admin.PostAsJsonAsync("/api/v1/reference-data/currencies",
            new CurrencyInput(TestCurrencies.NextCode(), "Night currency", "$", true)));
        var client = await ReadAsync<ClientResponse>(await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Night buyer", null, null, null)));
        var subscription = await ReadAsync<SubscriptionResponse>(await coach.PostAsJsonAsync($"/api/v1/clients/{client.Id}/subscriptions",
            new SubscriptionInput(package.Id, CairoDay, 1, 100, currency.Id, null, 0)));
        Assert.Equal(SubscriptionStatus.Active, subscription.Status);
        Assert.Contains((await coach.GetFromJsonAsync<Page>("/api/v1/clients?subscriptionStatus=Active"))!.Items, x => x.Id == client.Id);
    }

    [Fact]
    public async Task Work_done_after_midnight_counts_on_that_day()
    {
        await using var night = Night();
        var coachId = await night.CreateCoachAsync();
        var coach = InCairo((await night.CreateSignedInAccountAsync(AuthRoles.Coach, coachId)).Http);
        var client = await ReadAsync<ClientResponse>(await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Late worker", null, null, null)));
        var portal = InCairo((await night.CreateSignedInAccountAsync(AuthRoles.Client, coachId, client.Id)).Http);
        (await portal.PutAsJsonAsync($"/api/v1/me/progress/steps/{CairoDay:yyyy-MM-dd}", new StepsInput(9000))).EnsureSuccessStatusCode();
        // Everything recorded so far happened at 22:50 UTC.
        using (var scope = night.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoachHubDbContext>();
            var at = new DateTimeOffset(UtcDay, new TimeOnly(22, 50), TimeSpan.Zero);
            await db.Set<AuditEntry>().IgnoreQueryFilters().ExecuteUpdateAsync(x => x.SetProperty(entry => entry.OccurredAt, at));
            await db.Set<UserSession>().ExecuteUpdateAsync(x => x.SetProperty(session => session.CreatedAt, at).SetProperty(session => session.RotatedAt, at));
        }

        async Task<IReadOnlyList<DailyActivity>> ActivityAsync(HttpClient admin) =>
            (await admin.GetFromJsonAsync<AdminDashboard>($"/api/v1/dashboard/admin?from={UtcDay:yyyy-MM-dd}&to={CairoDay:yyyy-MM-dd}"))!.UserActivity;
        var inCairo = await ActivityAsync(InCairo(night.CreateAdminClient()));
        Assert.Equal([UtcDay, CairoDay], inCairo.Select(x => x.Date));
        Assert.Equal((0, 0), (inCairo[0].ActiveUsers, inCairo[0].Changes));
        Assert.True(inCairo[1].ActiveUsers >= 2 && inCairo[1].Changes > 0);
        Assert.True(Assert.Single(await ActivityAsync(night.CreateAdminClient())).Changes > 0);

        Assert.Equal(CairoDay, (await coach.GetFromJsonAsync<Page>("/api/v1/clients"))!.Items.Single(x => x.Id == client.Id).LastActivityOn);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("120", 120)]
    [InlineData("-720", -720)]
    [InlineData("840", 840)]
    [InlineData("841", 0)]
    [InlineData("-99999999999", 0)]
    [InlineData("two hours", 0)]
    public void An_offset_that_no_place_has_is_ignored(string? header, int minutes)
    {
        var context = new DefaultHttpContext();
        if (header is not null) context.Request.Headers[ReaderTimeProvider.Header] = header;
        var clock = new ReaderTimeProvider(new HttpContextAccessor { HttpContext = context });
        Assert.Equal(TimeSpan.FromMinutes(minutes), clock.GetLocalNow().Offset);
    }

    [Fact]
    public void Work_without_a_request_uses_the_UTC_day() =>
        Assert.Equal(TimeZoneInfo.Utc, new ReaderTimeProvider(new HttpContextAccessor()).LocalTimeZone);

    private WebApplicationFactory<Program> Night() =>
        factory.WithWebHostBuilder(host => host.ConfigureTestServices(services => services.AddSingleton<TimeProvider, NightClock>()));

    private static HttpClient InCairo(HttpClient http)
    {
        http.DefaultRequestHeaders.Add(ReaderTimeProvider.Header, "120");
        return http;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private sealed record Page(IReadOnlyList<ClientResponse> Items);

    private sealed class NightClock(IHttpContextAccessor accessor) : ReaderTimeProvider(accessor)
    {
        public override DateTimeOffset GetUtcNow() => new(UtcDay, new TimeOnly(22, 50), TimeSpan.Zero);
    }
}
