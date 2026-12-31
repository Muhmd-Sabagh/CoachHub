using System.Text.Json.Serialization;
using CoachHub.Domain.Common;

namespace CoachHub.Domain.Automations;

/// <summary>What an automatic step does for the client (P31).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AutomationStepKind>))]
public enum AutomationStepKind
{
    /// <summary>Sends a chat message in the coach's name.</summary>
    SendMessage,

    /// <summary>Asks the client to fill in an assessment form.</summary>
    AskForm,

    /// <summary>Gives the client an active copy of a diet plan template.</summary>
    GiveDietPlan,

    /// <summary>Gives the client an active copy of a workout plan template.</summary>
    GiveWorkoutPlan,

    /// <summary>Sets the client's check-in schedule.</summary>
    StartCheckIns
}

/// <summary>
/// What a step does and with what. Only the fields of its kind are set: the text of a message, the template of a plan
/// step, the form of a form or check-in step, and the cadence of a check-in step.
/// </summary>
public sealed record AutomationAction(
    AutomationStepKind Kind, string? Text = null, Guid? PlanId = null, Guid? FormDefinitionId = null,
    int? IntervalWeeks = null, DayOfWeek? DueWeekday = null)
{
    public const int MaximumTextLength = 2000;

    /// <summary>Stands for the client's name in a message.</summary>
    public const string NamePlaceholder = "{name}";

    /// <summary>The action with only its kind's fields, or an <see cref="ArgumentException"/> when one is missing.</summary>
    public AutomationAction Validated()
    {
        switch (Kind)
        {
            case AutomationStepKind.SendMessage:
                var text = Text?.Trim();
                if (string.IsNullOrEmpty(text)) throw new ArgumentException("Write the message.", "steps");
                if (text.Length > MaximumTextLength) throw new ArgumentException($"An automatic message has at most {MaximumTextLength} characters.", "steps");
                return new AutomationAction(Kind, text);
            case AutomationStepKind.AskForm:
                return new AutomationAction(Kind, FormDefinitionId: Form());
            case AutomationStepKind.GiveDietPlan or AutomationStepKind.GiveWorkoutPlan:
                if (PlanId is not { } plan || plan == Guid.Empty) throw new ArgumentException("Choose a plan template.", "steps");
                return new AutomationAction(Kind, PlanId: plan);
            case AutomationStepKind.StartCheckIns:
                if (IntervalWeeks is not { } weeks || !CheckIns.CheckInSchedule.Intervals.Contains(weeks))
                    throw new ArgumentException("Check in every 1, 2 or 4 weeks.", "steps");
                if (DueWeekday is not { } day || !Enum.IsDefined(day)) throw new ArgumentException("Choose the check-in day.", "steps");
                return new AutomationAction(Kind, FormDefinitionId: Form(), IntervalWeeks: weeks, DueWeekday: day);
            default:
                throw new ArgumentException("Unknown step.", "steps");
        }
    }

    private Guid Form() => FormDefinitionId is { } form && form != Guid.Empty ? form : throw new ArgumentException("Choose a form.", "steps");
}

/// <summary>
/// A coach's list of automatic steps (P31), each on a day counted from the client's start (day 1). It is the recipe:
/// a client who starts gets an <see cref="AutomationRun"/> with a copy, so later changes reach new starts only.
/// </summary>
public sealed class Automation : Entity, ITenantOwned
{
    public const int MaximumNameLength = 100;
    public const int MaximumSteps = 50;
    public const int MaximumDay = 365;

    private readonly List<AutomationStep> _steps = [];

    private Automation() { }

    public Guid CoachId { get; private set; }
    public string Name { get; private set; } = string.Empty;

    /// <summary>Switched off, nobody new starts it; clients who are on it go on.</summary>
    public bool IsActive { get; private set; }

    /// <summary>Whether every client the coach adds from now on starts it.</summary>
    public bool StartsForNewClients { get; private set; }

    /// <summary>The time of day its steps run, where the coach is.</summary>
    public TimeOnly RunsAt { get; private set; }

    /// <summary>The coach's distance from UTC when they last saved it.</summary>
    public int UtcOffsetMinutes { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public IReadOnlyCollection<AutomationStep> Steps => _steps;

    public static Automation Create(Guid coachId) => new() { CoachId = TenantKey.Required(coachId) };

    public void Set(
        string name, bool isActive, bool startsForNewClients, TimeOnly runsAt, int utcOffsetMinutes,
        IReadOnlyCollection<(int Day, AutomationAction Action)> steps, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(steps);
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Give the automatic steps a name.", nameof(name));
        if (name.Trim().Length > MaximumNameLength) throw new ArgumentException($"The name has at most {MaximumNameLength} characters.", nameof(name));
        if (steps.Count is 0 or > MaximumSteps) throw new ArgumentException($"Add 1 to {MaximumSteps} steps.", nameof(steps));
        if (steps.Any(x => x.Day is < 1 or > MaximumDay)) throw new ArgumentException($"A step's day is between 1 and {MaximumDay}.", nameof(steps));
        if (Math.Abs(utcOffsetMinutes) > 14 * 60) throw new ArgumentOutOfRangeException(nameof(utcOffsetMinutes));
        var valid = steps.Select((x, order) => AutomationStep.Create(Id, x.Day, order, x.Action.Validated())).ToArray();
        Name = name.Trim();
        IsActive = isActive;
        StartsForNewClients = startsForNewClients;
        RunsAt = new TimeOnly(runsAt.Hour, runsAt.Minute);
        UtcOffsetMinutes = utcOffsetMinutes;
        UpdatedAt = now;
        _steps.Clear();
        _steps.AddRange(valid);
    }
}

public sealed class AutomationStep : Entity
{
    private AutomationStep() { }

    public Guid AutomationId { get; private set; }
    public int Day { get; private set; }

    /// <summary>The coach's order, for steps on the same day.</summary>
    public int Order { get; private set; }
    public AutomationStepKind Kind { get; private set; }
    public string? Text { get; private set; }

    // A template or form by ID only: when it is gone, the step says so instead of blocking its deletion.
    public Guid? PlanId { get; private set; }
    public Guid? FormDefinitionId { get; private set; }
    public int? IntervalWeeks { get; private set; }
    public DayOfWeek? DueWeekday { get; private set; }

    public AutomationAction Action => new(Kind, Text, PlanId, FormDefinitionId, IntervalWeeks, DueWeekday);

    internal static AutomationStep Create(Guid automationId, int day, int order, AutomationAction action) => new()
    {
        AutomationId = automationId, Day = day, Order = order, Kind = action.Kind, Text = action.Text, PlanId = action.PlanId,
        FormDefinitionId = action.FormDefinitionId, IntervalWeeks = action.IntervalWeeks, DueWeekday = action.DueWeekday
    };
}
