using System.Text.Json.Serialization;

namespace CoachHub.Domain.Habits;

[JsonConverter(typeof(JsonStringEnumConverter<HabitDayState>))]
public enum HabitDayState
{
    /// <summary>The habit asks nothing on this day.</summary>
    Off,
    Done,
    Missed,
    /// <summary>Today, still possible.</summary>
    Open
}

/// <summary>A day of a habit, with what was recorded and the target that counted then.</summary>
public sealed record HabitDay(DateOnly Date, HabitDayState State, decimal? Value, decimal Target);

/// <summary>A badge for doing a habit <paramref name="Days"/> planned days in a row, and the day that earned it.</summary>
public sealed record HabitBadge(int Days, DateOnly EarnedOn);

/// <summary>
/// A habit's streak, badges and recent days (§65), calculated from what the client recorded, so a corrected day corrects
/// them too. A streak counts planned days done in a row: days the habit doesn't ask for neither add to it nor break it,
/// and today only adds to it, because the day isn't over.
/// </summary>
public sealed record HabitProgress(
    int CurrentStreak, int BestStreak, int DoneDays, int? RecentPercent, IReadOnlyList<HabitBadge> Badges, IReadOnlyList<HabitDay> RecentDays)
{
    /// <summary>The streaks that earn a badge.</summary>
    public static readonly IReadOnlyList<int> BadgeDays = [3, 7, 14, 30, 60, 100, 200, 365];

    /// <summary>The recent days are the last four weeks.</summary>
    public const int RecentDayCount = 28;

    public static HabitProgress Calculate(Habit habit, IReadOnlyDictionary<DateOnly, decimal> values, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(habit);
        ArgumentNullException.ThrowIfNull(values);
        int current = 0, best = 0, done = 0;
        var badges = new List<HabitBadge>();
        var recent = new List<HabitDay>();
        var last = habit.EndsOn < today ? habit.EndsOn.Value : today;
        for (var day = habit.StartsOn; day <= last; day = day.AddDays(1))
        {
            var target = habit.TermsOn(day).Target;
            decimal? value = values.TryGetValue(day, out var recorded) ? recorded : null;
            var state = !habit.IsDueOn(day) ? HabitDayState.Off
                : value >= target ? HabitDayState.Done
                : day == today ? HabitDayState.Open
                : HabitDayState.Missed;
            if (state == HabitDayState.Done)
            {
                done++;
                current++;
                if (current > best)
                {
                    best = current;
                    if (BadgeDays.Contains(best)) badges.Add(new HabitBadge(best, day));
                }
            }
            else if (state == HabitDayState.Missed) current = 0;
            if (day > today.AddDays(-RecentDayCount)) recent.Add(new HabitDay(day, state, value, target));
        }
        var counted = recent.Count(x => x.State is HabitDayState.Done or HabitDayState.Missed);
        return new HabitProgress(current, best, done,
            counted == 0 ? null : (int)Math.Round(100m * recent.Count(x => x.State == HabitDayState.Done) / counted, MidpointRounding.AwayFromZero),
            badges, recent);
    }
}
