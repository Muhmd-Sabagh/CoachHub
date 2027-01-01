using System.Text.Json.Serialization;
using CoachHub.Domain.Calendar;
using CoachHub.Domain.Common;

namespace CoachHub.Domain.Habits;

/// <summary>How a habit's day counts as done. Steps, water and sleep come from the client's own entries (P11).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<HabitKind>))]
public enum HabitKind
{
    /// <summary>Done or not done.</summary>
    CheckOff,
    /// <summary>A number the client enters, in the coach's own unit.</summary>
    Amount,
    Steps,
    WaterMl,
    SleepHours
}

/// <summary>What the coach can change about a habit. The target and the weekdays count from the day of the change.</summary>
public sealed record HabitDetails(string Name, string? Notes, string? Unit, decimal? Target, TrainingWeekdays Weekdays, DateOnly? EndsOn);

/// <summary>
/// A habit the coach gives a client (§65, P32): on its weekdays the client does it, from <see cref="StartsOn"/> to
/// <see cref="EndsOn"/>, both included. Streaks and badges are calculated from its days (<see cref="HabitProgress"/>).
/// </summary>
public sealed class Habit : Entity, ITenantOwned
{
    public const int MaximumNameLength = 100;
    public const int MaximumNotesLength = 500;
    public const int MaximumUnitLength = 20;
    public const decimal MaximumAmount = 100_000m;

    private readonly List<HabitTerms> _terms = [];

    private Habit() { }

    public Guid CoachId { get; private set; }
    public Guid ClientId { get; private set; }
    public HabitKind Kind { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Notes { get; private set; }
    /// <summary>The coach's unit of an <see cref="HabitKind.Amount"/>, such as "pages"; the other kinds have their own.</summary>
    public string? Unit { get; private set; }
    public DateOnly StartsOn { get; private set; }
    public DateOnly? EndsOn { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>The target and weekdays over time, so a change never rewrites days that have passed.</summary>
    public IReadOnlyCollection<HabitTerms> Terms => _terms;

    /// <summary>True when the days come from the client's progress entries instead of <see cref="HabitLog"/> rows.</summary>
    public bool IsTracked => Kind is HabitKind.Steps or HabitKind.WaterMl or HabitKind.SleepHours;

    public static Habit Create(Guid coachId, Guid clientId, HabitKind kind, DateOnly startsOn, HabitDetails details, DateOnly today, DateTimeOffset now)
    {
        if (clientId == Guid.Empty) throw new ArgumentException("A client is required.", nameof(clientId));
        if (!Enum.IsDefined(kind)) throw new ArgumentException("Unknown kind.", nameof(kind));
        if (startsOn < today || startsOn > today.AddDays(366)) throw new ArgumentException("A habit starts today or within a year.", nameof(startsOn));
        var habit = new Habit { CoachId = TenantKey.Required(coachId), ClientId = clientId, Kind = kind, StartsOn = startsOn, CreatedAt = now };
        habit.Apply(details, today, now);
        return habit;
    }

    public void Change(HabitDetails details, DateOnly today, DateTimeOffset now)
    {
        if (HasEnded(today)) throw new ArgumentException("This habit has ended. Add a new one instead.", "endsOn");
        Apply(details, today, now);
    }

    public bool HasEnded(DateOnly today) => EndsOn < today;

    /// <summary>The terms that count on a day.</summary>
    public HabitTerms TermsOn(DateOnly day) => _terms.Where(x => x.FromDate <= day).MaxBy(x => x.FromDate) ?? _terms.MinBy(x => x.FromDate)!;

    /// <summary>True when the habit asks something of the client on this day.</summary>
    public bool IsDueOn(DateOnly day) =>
        day >= StartsOn && !(day > EndsOn) && TermsOn(day).Weekdays.HasFlag(TrainingWeekdaySet.Flag(day.DayOfWeek));

    private void Apply(HabitDetails details, DateOnly today, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(details);
        var name = details.Name?.Trim();
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("Give the habit a name.", "name");
        if (name.Length > MaximumNameLength) throw new ArgumentException($"The name has at most {MaximumNameLength} characters.", "name");
        var notes = string.IsNullOrWhiteSpace(details.Notes) ? null : details.Notes.Trim();
        if (notes is { Length: > MaximumNotesLength }) throw new ArgumentException($"Notes have at most {MaximumNotesLength} characters.", "notes");
        var unit = Kind == HabitKind.Amount && !string.IsNullOrWhiteSpace(details.Unit) ? details.Unit.Trim() : null;
        if (unit is { Length: > MaximumUnitLength }) throw new ArgumentException($"A unit has at most {MaximumUnitLength} characters.", "unit");
        if ((details.Weekdays & ~TrainingWeekdays.All) != 0) throw new ArgumentException("Unknown weekday.", "weekdays");
        if (details.Weekdays == TrainingWeekdays.None) throw new ArgumentException("Choose at least one day of the week.", "weekdays");
        var from = today > StartsOn ? today : StartsOn;
        if (details.EndsOn < from) throw new ArgumentException("The last day cannot be before today or before the habit starts.", "endsOn");
        var target = Target(details.Target);

        (Name, Notes, Unit, EndsOn, UpdatedAt) = (name, notes, unit, details.EndsOn, now);
        if (_terms.Count > 0 && TermsOn(from) is var current && current.Target == target && current.Weekdays == details.Weekdays) return;
        if (_terms.SingleOrDefault(x => x.FromDate == from) is { } same) same.Change(target, details.Weekdays);
        else _terms.Add(HabitTerms.Create(this, from, target, details.Weekdays));
    }

    /// <summary>The limits of steps, water and sleep are those of the client's daily targets (P11).</summary>
    private decimal Target(decimal? value)
    {
        if (Kind == HabitKind.CheckOff) return 1;
        if (value is not { } target) throw new ArgumentException("Enter a target.", "target");
        if (Kind is HabitKind.Steps or HabitKind.WaterMl && decimal.Truncate(target) != target) throw new ArgumentException("Enter a whole number.", "target");
        var (minimum, maximum, message) = Kind switch
        {
            HabitKind.Steps => (100m, 100_000m, "A steps target is 100–100,000."),
            HabitKind.WaterMl => (250m, 10_000m, "A water target is 250–10,000 ml."),
            HabitKind.SleepHours => (3m, 14m, "A sleep target is 3–14 hours."),
            _ => (0.01m, MaximumAmount, "A target is more than 0 and at most 100,000, with up to two decimals.")
        };
        return target >= minimum && target <= maximum && decimal.Round(target, 2) == target ? target : throw new ArgumentException(message, "target");
    }
}

/// <summary>A habit's target and weekdays from a day on, until the next terms.</summary>
public sealed class HabitTerms : Entity, ITenantOwned
{
    private HabitTerms() { }

    public Guid CoachId { get; private set; }
    public Guid ClientId { get; private set; }
    public Guid HabitId { get; private set; }
    public DateOnly FromDate { get; private set; }
    public decimal Target { get; private set; }
    public TrainingWeekdays Weekdays { get; private set; }

    internal static HabitTerms Create(Habit habit, DateOnly from, decimal target, TrainingWeekdays weekdays) => new()
    {
        CoachId = habit.CoachId, ClientId = habit.ClientId, HabitId = habit.Id, FromDate = from, Target = target, Weekdays = weekdays
    };

    internal void Change(decimal target, TrainingWeekdays weekdays) => (Target, Weekdays) = (target, weekdays);
}

/// <summary>What the client recorded for a habit on a day: 1 for a check-off, otherwise the amount.</summary>
public sealed class HabitLog : Entity, ITenantOwned
{
    private HabitLog() { }

    public Guid CoachId { get; private set; }
    public Guid ClientId { get; private set; }
    public Guid HabitId { get; private set; }
    public DateOnly Date { get; private set; }
    public decimal Value { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static HabitLog Create(Habit habit, DateOnly date, decimal value, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(habit);
        if (habit.IsTracked) throw new ArgumentException("This habit is filled in from your progress entries.", "value");
        if (!habit.IsDueOn(date)) throw new ArgumentException("The habit is not planned for this day.", nameof(date));
        var log = new HabitLog { CoachId = habit.CoachId, ClientId = habit.ClientId, HabitId = habit.Id, Date = date };
        log.Change(habit, value, now);
        return log;
    }

    public void Change(Habit habit, decimal value, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(habit);
        if (habit.Kind == HabitKind.CheckOff && value != 1) throw new ArgumentException("This habit is done or not done.", nameof(value));
        if (value <= 0 || value > Habit.MaximumAmount || decimal.Round(value, 2) != value)
            throw new ArgumentException("An amount is more than 0 and at most 100,000, with up to two decimals.", nameof(value));
        (Value, UpdatedAt) = (value, now);
    }
}
