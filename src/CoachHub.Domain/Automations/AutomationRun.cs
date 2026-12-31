using System.Text.Json.Serialization;
using CoachHub.Domain.Clients;
using CoachHub.Domain.Common;

namespace CoachHub.Domain.Automations;

[JsonConverter(typeof(JsonStringEnumConverter<AutomationRunStatus>))]
public enum AutomationRunStatus
{
    /// <summary>Waits until the client has set a password; that day is day 1.</summary>
    Waiting,
    Running,
    Finished,
    Stopped
}

[JsonConverter(typeof(JsonStringEnumConverter<AutomationStepStatus>))]
public enum AutomationStepStatus { Pending, Done, Skipped, Failed }

/// <summary>Why a step did not do its work.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AutomationProblem>))]
public enum AutomationProblem
{
    /// <summary>The plan template was deleted, or given to a client.</summary>
    PlanMissing,

    /// <summary>The form was deleted, archived or never published.</summary>
    FormUnavailable,

    /// <summary>Skipped: the client already sent the initial assessment.</summary>
    AlreadyAnswered,

    /// <summary>Skipped: it was due more than <see cref="AutomationRun.LateDays"/> days earlier.</summary>
    TooLate,

    /// <summary>Anything else; the log has the details.</summary>
    Unexpected
}

/// <summary>
/// One client going through a coach's automatic steps (P31): a copy of the steps with the moment each is due. It belongs
/// to the coach who started it and ends when the client is deactivated or moves to another coach.
/// </summary>
public sealed class AutomationRun : Entity, ITenantOwned
{
    /// <summary>A step missed by more than this, for example while the workspace was read-only, is skipped.</summary>
    public const int LateDays = 7;

    private readonly List<AutomationRunStep> _steps = [];

    private AutomationRun() { }

    public Guid CoachId { get; private set; }
    public Guid ClientId { get; private set; }

    /// <summary>The recipe it was copied from, by ID only: it may be changed or deleted.</summary>
    public Guid AutomationId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public TimeOnly RunsAt { get; private set; }
    public int UtcOffsetMinutes { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Day 1; null while waiting for the client's login.</summary>
    public DateOnly? StartedOn { get; private set; }
    public DateTimeOffset? EndedAt { get; private set; }
    public bool WasStopped { get; private set; }
    public IReadOnlyCollection<AutomationRunStep> Steps => _steps;

    public AutomationRunStatus Status =>
        EndedAt is not null ? WasStopped ? AutomationRunStatus.Stopped : AutomationRunStatus.Finished
        : StartedOn is null ? AutomationRunStatus.Waiting : AutomationRunStatus.Running;

    public static AutomationRun For(Automation automation, Client client, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(automation);
        ArgumentNullException.ThrowIfNull(client);
        if (automation.CoachId != client.CoachId) throw new ArgumentException("The client belongs to another coach.", nameof(client));
        var run = new AutomationRun
        {
            CoachId = automation.CoachId, ClientId = client.Id, AutomationId = automation.Id, Name = automation.Name,
            RunsAt = automation.RunsAt, UtcOffsetMinutes = automation.UtcOffsetMinutes, CreatedAt = now
        };
        run._steps.AddRange(automation.Steps.OrderBy(x => x.Day).ThenBy(x => x.Order)
            .Select((x, order) => AutomationRunStep.Create(run, x.Day, order, x.Action)));
        return run;
    }

    /// <summary>Makes today, where the coach is, day 1 and plans every step.</summary>
    public void Start(DateTimeOffset now)
    {
        if (Status != AutomationRunStatus.Waiting) throw new InvalidOperationException("The automatic steps have already started.");
        var offset = TimeSpan.FromMinutes(UtcOffsetMinutes);
        var first = DateOnly.FromDateTime(now.ToOffset(offset).DateTime);
        StartedOn = first;
        foreach (var step in _steps)
            step.Plan(new DateTimeOffset(first.AddDays(step.Day - 1).ToDateTime(RunsAt), offset).ToUniversalTime());
    }

    /// <summary>The calendar day a step is due where the coach is.</summary>
    public DateOnly DayOf(AutomationRunStep step) => StartedOn!.Value.AddDays(step.Day - 1);

    public void Stop(DateTimeOffset now)
    {
        if (EndedAt is not null) throw new InvalidOperationException("The automatic steps have already ended.");
        EndedAt = now;
        WasStopped = true;
    }

    public void Complete(Guid stepId, DateTimeOffset now) => Close(stepId, AutomationStepStatus.Done, null, now);

    public void Skip(Guid stepId, AutomationProblem? reason, DateTimeOffset now) => Close(stepId, AutomationStepStatus.Skipped, reason, now);

    public void Fail(Guid stepId, AutomationProblem problem, DateTimeOffset now) => Close(stepId, AutomationStepStatus.Failed, problem, now);

    /// <summary>Tries a failed step again at once, also when the rest has finished.</summary>
    public void Retry(Guid stepId, DateTimeOffset now)
    {
        if (WasStopped) throw new InvalidOperationException("The automatic steps have already ended.");
        var step = Step(stepId);
        if (step.Status != AutomationStepStatus.Failed) throw new InvalidOperationException("Only a failed step can be tried again.");
        step.Reopen(now);
        EndedAt = null;
    }

    private void Close(Guid stepId, AutomationStepStatus status, AutomationProblem? problem, DateTimeOffset now)
    {
        if (EndedAt is not null) throw new InvalidOperationException("The automatic steps have already ended.");
        var step = Step(stepId);
        if (step.Status != AutomationStepStatus.Pending) throw new InvalidOperationException("This step has already run.");
        step.Close(status, problem, now);
        if (_steps.All(x => x.Status != AutomationStepStatus.Pending)) EndedAt = now;
    }

    private AutomationRunStep Step(Guid id) =>
        _steps.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("Unknown step.", nameof(id));
}

public sealed class AutomationRunStep : Entity, ITenantOwned
{
    private AutomationRunStep() { }

    public Guid CoachId { get; private set; }
    public Guid ClientId { get; private set; }
    public Guid AutomationRunId { get; private set; }
    public int Day { get; private set; }
    public int Order { get; private set; }
    public AutomationStepKind Kind { get; private set; }
    public string? Text { get; private set; }
    public Guid? PlanId { get; private set; }
    public Guid? FormDefinitionId { get; private set; }
    public int? IntervalWeeks { get; private set; }
    public DayOfWeek? DueWeekday { get; private set; }

    /// <summary>When it runs; null until the client starts.</summary>
    public DateTimeOffset? DueAt { get; private set; }
    public AutomationStepStatus Status { get; private set; }
    public AutomationProblem? Problem { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }

    public AutomationAction Action => new(Kind, Text, PlanId, FormDefinitionId, IntervalWeeks, DueWeekday);

    internal static AutomationRunStep Create(AutomationRun run, int day, int order, AutomationAction action) => new()
    {
        CoachId = run.CoachId, ClientId = run.ClientId, AutomationRunId = run.Id, Day = day, Order = order, Kind = action.Kind, Text = action.Text, PlanId = action.PlanId,
        FormDefinitionId = action.FormDefinitionId, IntervalWeeks = action.IntervalWeeks, DueWeekday = action.DueWeekday
    };

    internal void Plan(DateTimeOffset dueAt) => DueAt = dueAt;

    internal void Close(AutomationStepStatus status, AutomationProblem? problem, DateTimeOffset now) =>
        (Status, Problem, ClosedAt) = (status, problem, now);

    internal void Reopen(DateTimeOffset now) => (Status, Problem, ClosedAt, DueAt) = (AutomationStepStatus.Pending, null, null, now);
}
