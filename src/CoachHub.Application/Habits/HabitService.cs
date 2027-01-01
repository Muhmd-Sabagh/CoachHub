using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Models;
using CoachHub.Application.Progress;
using CoachHub.Domain.Calendar;
using CoachHub.Domain.Habits;
using CoachHub.Domain.Progress;

namespace CoachHub.Application.Habits;

/// <summary>
/// Habits (§65, P32): the coach gives them to a client, the client records the days. Steps, water and sleep habits read
/// the client's own entries (P11), so nothing is entered twice. Streaks and badges are calculated, never stored.
/// </summary>
public sealed class HabitService(IHabitRepository habits, IProgressRepository progress, TimeProvider timeProvider)
{
    /// <summary>How many habits a client can have at once.</summary>
    public const int MaximumCurrentHabits = 20;

    /// <summary>A forgotten day can still be recorded for this long.</summary>
    public const int RecordableDays = 7;

    public async Task<IReadOnlyList<HabitResponse>> ListAsync(Guid clientId, CancellationToken cancellationToken)
    {
        await ClientCoachAsync(clientId, cancellationToken);
        var list = await habits.ListAsync(clientId, cancellationToken);
        if (list.Count == 0) return [];
        var logs = (await habits.ListLogsAsync(clientId, cancellationToken)).ToLookup(x => x.HabitId);
        var tracked = new Dictionary<HabitKind, IReadOnlyDictionary<DateOnly, decimal>>();
        foreach (var kind in list.Where(x => x.IsTracked).Select(x => x.Kind).Distinct())
            tracked[kind] = await EntriesAsync(clientId, kind, list.Where(x => x.Kind == kind).Min(x => x.StartsOn), cancellationToken);
        var today = timeProvider.Today();
        return list.OrderBy(x => x.HasEnded(today)).ThenBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Select(x => Map(x, x.IsTracked ? tracked[x.Kind] : logs[x.Id].ToDictionary(log => log.Date, log => log.Value), today)).ToArray();
    }

    public async Task<HabitResponse> CreateAsync(Guid clientId, HabitInput input, CancellationToken cancellationToken)
    {
        var coachId = await ClientCoachAsync(clientId, cancellationToken);
        var today = timeProvider.Today();
        if ((await habits.ListAsync(clientId, cancellationToken)).Count(x => !x.HasEnded(today)) >= MaximumCurrentHabits)
            throw new ConflictException($"A client has at most {MaximumCurrentHabits} habits at once. End one first.");
        var habit = DomainValidation.Run(() => Habit.Create(coachId, clientId, input.Kind, input.StartsOn ?? today, Details(input), today,
            timeProvider.GetUtcNow()), "name");
        progress.Add(habit);
        await progress.SaveChangesAsync(cancellationToken);
        return await GetAsync(clientId, habit.Id, cancellationToken);
    }

    public async Task<HabitResponse> UpdateAsync(Guid clientId, Guid id, HabitInput input, CancellationToken cancellationToken)
    {
        var habit = await RequiredAsync(clientId, id, cancellationToken);
        DomainValidation.Run(() => habit.Change(Details(input), timeProvider.Today(), timeProvider.GetUtcNow()), "name");
        await progress.SaveChangesAsync(cancellationToken);
        return await GetAsync(clientId, id, cancellationToken);
    }

    /// <summary>Deletes a habit nobody used. One with recorded days is ended instead, so the client keeps streak and badges.</summary>
    public async Task DeleteAsync(Guid clientId, Guid id, CancellationToken cancellationToken)
    {
        var habit = await RequiredAsync(clientId, id, cancellationToken);
        if (await habits.HasLogsAsync(id, cancellationToken))
            throw new ConflictException("The client has recorded days for this habit. Set its last day instead.");
        progress.Remove(habit);
        await progress.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The client records a day, changes it, or clears it.</summary>
    public async Task<HabitResponse> RecordAsync(Guid clientId, Guid id, DateOnly date, HabitDayInput input, CancellationToken cancellationToken)
    {
        var habit = await RequiredAsync(clientId, id, cancellationToken);
        var today = timeProvider.UtcToday();
        if (date > today.AddDays(1)) throw Validation("date", "An entry cannot be dated in the future.");
        // One more day than offered, because the client's today can be the day before the UTC one.
        if (date < today.AddDays(-RecordableDays)) throw Validation("date", "The day is too far back to change.");
        var log = await habits.FindLogAsync(id, date, cancellationToken);
        var now = timeProvider.GetUtcNow();
        if (input.Value is not { } value)
        {
            if (log is not null) progress.Remove(log);
        }
        else if (log is null) progress.Add(DomainValidation.Run(() => HabitLog.Create(habit, date, value, now), "value"));
        else DomainValidation.Run(() => log.Change(habit, value, now), "value");
        await progress.SaveChangesAsync(cancellationToken);
        return await GetAsync(clientId, id, cancellationToken);
    }

    private async Task<HabitResponse> GetAsync(Guid clientId, Guid id, CancellationToken cancellationToken) =>
        (await ListAsync(clientId, cancellationToken)).Single(x => x.Id == id);

    private async Task<IReadOnlyDictionary<DateOnly, decimal>> EntriesAsync(Guid clientId, HabitKind kind, DateOnly from, CancellationToken cancellationToken)
    {
        // Nothing is ever dated after tomorrow, so the range only needs its start.
        var to = timeProvider.UtcToday().AddDays(1);
        return kind switch
        {
            HabitKind.Steps => (await progress.ListAsync<StepsEntry>(clientId, from, to, cancellationToken)).ToDictionary(x => x.Date, x => (decimal)x.Steps),
            HabitKind.WaterMl => (await progress.ListAsync<WaterEntry>(clientId, from, to, cancellationToken)).GroupBy(x => x.Date)
                .ToDictionary(x => x.Key, x => (decimal)x.Sum(entry => entry.AmountMl)),
            HabitKind.SleepHours => (await progress.ListAsync<SleepEntry>(clientId, from, to, cancellationToken)).ToDictionary(x => x.Date, x => x.Hours),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private static HabitResponse Map(Habit habit, IReadOnlyDictionary<DateOnly, decimal> values, DateOnly today)
    {
        var terms = habit.TermsOn(today);
        return new HabitResponse(habit.Id, habit.Kind, habit.Name, habit.Notes, habit.Unit, terms.Target, TrainingWeekdaySet.Days(terms.Weekdays),
            habit.StartsOn, habit.EndsOn, habit.HasEnded(today), habit.IsTracked, HabitProgress.Calculate(habit, values, today));
    }

    private static HabitDetails Details(HabitInput input) =>
        new(input.Name, input.Notes, input.Unit, input.Target, TrainingWeekdaySet.Of(input.Weekdays ?? []), input.EndsOn);

    private async Task<Habit> RequiredAsync(Guid clientId, Guid id, CancellationToken cancellationToken)
    {
        await ClientCoachAsync(clientId, cancellationToken);
        var habit = await habits.FindAsync(id, cancellationToken);
        return habit is not null && habit.ClientId == clientId ? habit : throw new NotFoundException("Habit", id);
    }

    private async Task<Guid> ClientCoachAsync(Guid clientId, CancellationToken cancellationToken) =>
        await progress.FindClientCoachIdAsync(clientId, cancellationToken) ?? throw new NotFoundException("Client", clientId);

    private static ValidationException Validation(string key, string message) => new(new Dictionary<string, string[]> { [key] = [message] });
}
