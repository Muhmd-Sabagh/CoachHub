using System.Net;
using System.Net.Http.Json;
using CoachHub.Application.Auth;
using CoachHub.Application.Clients;
using CoachHub.Application.Habits;
using CoachHub.Application.Progress;
using CoachHub.Domain.Habits;
using CoachHub.Infrastructure.Persistence;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.Habits;

/// <summary>P32 on SQL Server: the coach gives habits, the client records the days, both see the streak and badges.</summary>
public sealed class HabitTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);
    private static readonly DayOfWeek[] EveryDay = Enum.GetValues<DayOfWeek>();

    [Fact]
    public async Task The_client_records_days_and_both_see_the_streak_and_the_badge()
    {
        var s = await SetUpAsync();
        var habit = await CreateAsync(s, new(HabitKind.Amount, "Read", "Before bed", "pages", 10, EveryDay));
        await ShiftAsync(habit.Id, -3);

        habit = await RecordAsync(s, habit.Id, Today.AddDays(-2), 12);
        habit = await RecordAsync(s, habit.Id, Today.AddDays(-1), 4);
        Assert.Equal((0, HabitDayState.Missed), (habit.Progress.CurrentStreak, habit.Progress.RecentDays[^2].State));
        habit = await RecordAsync(s, habit.Id, Today.AddDays(-1), 10);
        Assert.Empty(habit.Progress.Badges);
        habit = await RecordAsync(s, habit.Id, Today, 10.5m);
        Assert.Equal((3, 3), (habit.Progress.CurrentStreak, Assert.Single(habit.Progress.Badges).Days));

        // The coach's list shows the same; the export holds the days.
        var seen = Assert.Single((await s.Coach.GetFromJsonAsync<HabitResponse[]>($"/api/v1/clients/{s.ClientId}/habits"))!);
        Assert.Equal((3, 75, "pages", 10m), (seen.Progress.CurrentStreak, seen.Progress.RecentPercent!.Value, seen.Unit!, seen.Target));
        Assert.Contains($"{Today:yyyy-MM-dd},Habit: Read,10.5", await s.Coach.GetStringAsync($"/api/v1/exports/clients/{s.ClientId}/Progress"), StringComparison.Ordinal);

        // Clearing today takes the day and its badge back.
        habit = await RecordAsync(s, habit.Id, Today, null);
        Assert.Equal((2, 0), (habit.Progress.CurrentStreak, habit.Progress.Badges.Count));
    }

    [Fact]
    public async Task Steps_water_and_sleep_habits_fill_in_from_the_clients_own_entries()
    {
        var s = await SetUpAsync();
        var steps = await CreateAsync(s, new(HabitKind.Steps, "Walk", null, null, 8000, EveryDay));
        var water = await CreateAsync(s, new(HabitKind.WaterMl, "Drink", null, null, 2000, EveryDay));
        var sleep = await CreateAsync(s, new(HabitKind.SleepHours, "Sleep", null, null, 7.5m, EveryDay));
        (await s.Portal.PutAsJsonAsync($"/api/v1/me/progress/steps/{Today:yyyy-MM-dd}", new StepsInput(9000))).EnsureSuccessStatusCode();
        foreach (var _ in new[] { 1, 2 }) (await s.Portal.PostAsJsonAsync("/api/v1/me/progress/water", new WaterInput(Today, 750))).EnsureSuccessStatusCode();
        (await s.Portal.PutAsJsonAsync($"/api/v1/me/progress/sleep/{Today:yyyy-MM-dd}", new SleepInput(7.5m, null))).EnsureSuccessStatusCode();

        var list = (await s.Portal.GetFromJsonAsync<HabitResponse[]>("/api/v1/me/habits"))!.ToDictionary(x => x.Id, x => x.Progress.RecentDays[^1]);
        Assert.Equal((HabitDayState.Done, 9000m), (list[steps.Id].State, list[steps.Id].Value!.Value));
        Assert.Equal((HabitDayState.Open, 1500m), (list[water.Id].State, list[water.Id].Value!.Value));
        Assert.Equal(HabitDayState.Done, list[sleep.Id].State);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutDayAsync(s.Portal, steps.Id, Today, 1)).StatusCode);
    }

    [Fact]
    public async Task The_coach_changes_ends_and_deletes_a_habit_within_the_rules()
    {
        var s = await SetUpAsync();
        var input = new HabitInput(HabitKind.CheckOff, "Stretch", null, "ignored", null, EveryDay);
        var habit = await CreateAsync(s, input);
        Assert.Equal((1m, (string?)null), (habit.Target, habit.Unit));
        await ShiftAsync(habit.Id, -2);
        await RecordAsync(s, habit.Id, Today.AddDays(-1), 1);

        habit = await ReadAsync(await s.Coach.PutAsJsonAsync($"{Url(s)}/{habit.Id}", input with { Name = "Stretch well", Weekdays = [Today.DayOfWeek], EndsOn = Today }));
        Assert.Equal(("Stretch well", Today, 1), (habit.Name, habit.EndsOn!.Value, habit.Progress.CurrentStreak));
        Assert.Equal([Today.DayOfWeek], habit.Weekdays);
        // Used, so it can't be deleted; a habit nobody used can.
        Assert.Equal(HttpStatusCode.Conflict, (await s.Coach.DeleteAsync($"{Url(s)}/{habit.Id}")).StatusCode);
        var unused = await CreateAsync(s, input);
        (await s.Coach.DeleteAsync($"{Url(s)}/{unused.Id}")).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.BadRequest, (await PutDayAsync(s.Portal, habit.Id, Today.AddDays(2), 1)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutDayAsync(s.Portal, habit.Id, Today.AddDays(-8), 1)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Coach.PostAsJsonAsync(Url(s), input with { Weekdays = [] })).StatusCode);

        await ShiftAsync(habit.Id, -1);
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Coach.PutAsJsonAsync($"{Url(s)}/{habit.Id}", input)).StatusCode);
    }

    [Fact]
    public async Task Habits_stay_with_their_coach_and_client_and_follow_a_handover()
    {
        var s = await SetUpAsync();
        var other = await SetUpAsync();
        var habit = await CreateAsync(s, new(HabitKind.CheckOff, "Walk", null, null, null, EveryDay));
        await RecordAsync(s, habit.Id, Today, 1);

        Assert.Equal(HttpStatusCode.NotFound, (await other.Coach.GetAsync(Url(s))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Coach.DeleteAsync($"{Url(other)}/{habit.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PutDayAsync(other.Portal, habit.Id, Today, 1)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Portal.GetAsync(Url(s))).StatusCode);

        var offer = (await (await s.Coach.PostAsJsonAsync($"/api/v1/clients/{s.ClientId}/handover", new HandoverOfferInput(other.Email, null)))
            .Content.ReadFromJsonAsync<HandoverResponse>())!;
        (await s.Portal.PostAsync($"/api/v1/me/handovers/{offer.Id}/accept", null)).EnsureSuccessStatusCode();
        (await other.Coach.PostAsync($"/api/v1/handovers/{offer.Id}/accept", null)).EnsureSuccessStatusCode();
        Assert.Equal(1, Assert.Single((await other.Coach.GetFromJsonAsync<HabitResponse[]>(Url(s)))!).Progress.CurrentStreak);
    }

    private sealed record Setup(HttpClient Coach, string Email, HttpClient Portal, Guid ClientId);

    private async Task<Setup> SetUpAsync()
    {
        var coachId = await factory.CreateCoachAsync();
        var coach = await factory.CreateSignedInAccountAsync(AuthRoles.Coach, coachId);
        var client = (await (await coach.Http.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Mona " + Guid.NewGuid().ToString("N")[..6], null, null, null)))
            .Content.ReadFromJsonAsync<ClientResponse>())!;
        return new(coach.Http, coach.Email, (await factory.CreateSignedInAccountAsync(AuthRoles.Client, coachId, client.Id)).Http, client.Id);
    }

    private static string Url(Setup s) => $"/api/v1/clients/{s.ClientId}/habits";
    private static async Task<HabitResponse> CreateAsync(Setup s, HabitInput input) => await ReadAsync(await s.Coach.PostAsJsonAsync(Url(s), input));
    private static async Task<HabitResponse> RecordAsync(Setup s, Guid id, DateOnly date, decimal? value) => await ReadAsync(await PutDayAsync(s.Portal, id, date, value));
    private static Task<HttpResponseMessage> PutDayAsync(HttpClient http, Guid id, DateOnly date, decimal? value) =>
        http.PutAsJsonAsync($"/api/v1/me/habits/{id}/days/{date:yyyy-MM-dd}", new HabitDayInput(value));

    private static async Task<HabitResponse> ReadAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<HabitResponse>())!;
    }

    /// <summary>Moves a habit's dates, as if it had been given earlier.</summary>
    private async Task ShiftAsync(Guid id, int days)
    {
        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CoachHubDbContext>();
        await dbContext.Set<Habit>().Where(x => x.Id == id).ExecuteUpdateAsync(x => x
            .SetProperty(habit => habit.StartsOn, habit => habit.StartsOn.AddDays(days)).SetProperty(habit => habit.EndsOn, habit => habit.EndsOn!.Value.AddDays(days)));
        await dbContext.Set<HabitTerms>().Where(x => x.HabitId == id).ExecuteUpdateAsync(x => x.SetProperty(terms => terms.FromDate, terms => terms.FromDate.AddDays(days)));
    }
}
