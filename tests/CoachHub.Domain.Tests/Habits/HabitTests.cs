using CoachHub.Domain.Calendar;
using CoachHub.Domain.Habits;

namespace CoachHub.Domain.Tests.Habits;

/// <summary>P32: a habit's days, streak and badges.</summary>
public sealed class HabitTests
{
    /// <summary>A Monday.</summary>
    private static readonly DateOnly Start = new(2026, 11, 2);
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Planned_days_in_a_row_make_the_streak_and_today_never_breaks_it()
    {
        var habit = New();
        var open = HabitProgress.Calculate(habit, Done(0, 1, 2), Start.AddDays(3));
        Assert.Equal((3, 3, 3, (int?)100), (open.CurrentStreak, open.BestStreak, open.DoneDays, open.RecentPercent));
        Assert.Equal(HabitDayState.Open, open.RecentDays[^1].State);
        Assert.Equal(4, HabitProgress.Calculate(habit, Done(0, 1, 2, 3), Start.AddDays(3)).CurrentStreak);

        var missed = HabitProgress.Calculate(habit, Done(0, 1, 2), Start.AddDays(4));
        Assert.Equal((0, 3, (int?)75), (missed.CurrentStreak, missed.BestStreak, missed.RecentPercent));
        Assert.Equal(HabitDayState.Missed, missed.RecentDays[3].State);
    }

    [Fact]
    public void Days_the_habit_does_not_ask_for_neither_add_to_the_streak_nor_break_it()
    {
        var habit = New(weekdays: TrainingWeekdays.Monday | TrainingWeekdays.Wednesday | TrainingWeekdays.Friday);
        // Monday, Tuesday (not planned), Wednesday, Friday; now it is Sunday.
        var progress = HabitProgress.Calculate(habit, Done(0, 1, 2, 4), Start.AddDays(6));
        Assert.Equal((3, 3), (progress.CurrentStreak, progress.DoneDays));
        Assert.Equal(HabitDayState.Off, progress.RecentDays[1].State);
    }

    [Fact]
    public void A_badge_is_earned_once_on_the_day_the_streak_reaches_it()
    {
        // Three in a row, a miss, then seven in a row: the second run of three earns nothing new.
        var progress = HabitProgress.Calculate(New(), Done([0, 1, 2, .. Enumerable.Range(4, 7)]), Start.AddDays(10));
        Assert.Equal([new HabitBadge(3, Start.AddDays(2)), new HabitBadge(7, Start.AddDays(10))], progress.Badges);
        Assert.Equal(7, progress.CurrentStreak);
    }

    [Fact]
    public void A_new_target_or_new_weekdays_leave_the_days_before_as_they_were()
    {
        var habit = New(HabitKind.Amount, 10);
        var values = Enumerable.Range(0, 5).ToDictionary(x => Start.AddDays(x), _ => 10m);
        habit.Change(Details(20, TrainingWeekdays.Monday | TrainingWeekdays.Thursday), Start.AddDays(3), Now);
        var progress = HabitProgress.Calculate(habit, values, Start.AddDays(4));
        Assert.Equal([HabitDayState.Done, HabitDayState.Done, HabitDayState.Done, HabitDayState.Missed, HabitDayState.Off], progress.RecentDays.Select(x => x.State));
        Assert.Equal([10m, 10m, 10m, 20m, 20m], progress.RecentDays.Select(x => x.Target));

        // A second change on the same day replaces the first; saving the same terms again adds none.
        habit.Change(Details(10, TrainingWeekdays.All), Start.AddDays(3), Now);
        habit.Change(Details(10, TrainingWeekdays.All), Start.AddDays(4), Now);
        Assert.Equal(2, habit.Terms.Count);
        Assert.Equal(5, HabitProgress.Calculate(habit, values, Start.AddDays(4)).CurrentStreak);
    }

    [Fact]
    public void An_ended_habit_keeps_its_streak_and_cannot_change()
    {
        var habit = New();
        habit.Change(Details(null, endsOn: Start.AddDays(2)), Start, Now);
        var progress = HabitProgress.Calculate(habit, Done(0, 1, 2), Start.AddDays(20));
        Assert.Equal((3, Start.AddDays(2)), (progress.CurrentStreak, progress.RecentDays[^1].Date));
        Assert.False(habit.HasEnded(Start.AddDays(2)));
        Assert.Throws<ArgumentException>(() => habit.Change(Details(null), Start.AddDays(3), Now));
    }

    [Fact]
    public void The_recent_days_are_the_last_four_weeks_and_a_future_habit_has_none()
    {
        Assert.Equal(28, HabitProgress.Calculate(New(), Done(), Start.AddDays(60)).RecentDays.Count);
        var later = Habit.Create(Guid.NewGuid(), Guid.NewGuid(), HabitKind.CheckOff, Start.AddDays(5), Details(null), Start, Now);
        var progress = HabitProgress.Calculate(later, Done(), Start);
        Assert.Empty(progress.RecentDays);
        Assert.Null(progress.RecentPercent);
        // Changed before it starts: the first terms are replaced.
        later.Change(Details(null, TrainingWeekdays.Sunday), Start.AddDays(1), Now);
        Assert.Equal(Start.AddDays(5), Assert.Single(later.Terms).FromDate);
    }

    [Theory]
    [InlineData(HabitKind.Amount, null)]
    [InlineData(HabitKind.Amount, 0.0)]
    [InlineData(HabitKind.Amount, 1.234)]
    [InlineData(HabitKind.Steps, 99.0)]
    [InlineData(HabitKind.Steps, 5000.5)]
    [InlineData(HabitKind.WaterMl, 10001.0)]
    [InlineData(HabitKind.SleepHours, 15.0)]
    public void A_target_has_the_limits_of_its_kind(HabitKind kind, double? target) =>
        Assert.Equal("target", Assert.Throws<ArgumentException>(() => New(kind, (decimal?)target)).ParamName);

    [Fact]
    public void Days_are_recorded_only_where_the_habit_asks_for_them()
    {
        var habit = New(weekdays: TrainingWeekdays.Monday);
        Assert.Throws<ArgumentException>(() => HabitLog.Create(habit, Start.AddDays(1), 1, Now));
        Assert.Throws<ArgumentException>(() => HabitLog.Create(habit, Start.AddDays(-7), 1, Now));
        Assert.Throws<ArgumentException>(() => HabitLog.Create(habit, Start, 2, Now));
        Assert.Throws<ArgumentException>(() => HabitLog.Create(New(HabitKind.Steps, 8000), Start, 9000, Now));
        Assert.Equal(1, HabitLog.Create(habit, Start, 1, Now).Value);
        Assert.Throws<ArgumentException>(() => New(weekdays: TrainingWeekdays.None));
        Assert.Throws<ArgumentException>(() => habit.Change(Details(null, endsOn: Start.AddDays(-1)), Start, Now));
    }

    private static Habit New(HabitKind kind = HabitKind.CheckOff, decimal? target = null, TrainingWeekdays weekdays = TrainingWeekdays.All) =>
        Habit.Create(Guid.NewGuid(), Guid.NewGuid(), kind, Start, Details(target, weekdays), Start, Now);

    private static HabitDetails Details(decimal? target, TrainingWeekdays weekdays = TrainingWeekdays.All, DateOnly? endsOn = null) =>
        new("Read", null, "pages", target, weekdays, endsOn);

    private static Dictionary<DateOnly, decimal> Done(params int[] days) => days.ToDictionary(x => Start.AddDays(x), _ => 1m);
}
