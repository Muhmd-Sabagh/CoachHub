using System.Text.Json.Serialization;
using CoachHub.Domain.Automations;
using CoachHub.Domain.Clients;

namespace CoachHub.Application.Automations;

public sealed record AutomationStepInput(
    int Day, AutomationStepKind Kind, string? Text = null, Guid? PlanId = null, Guid? FormDefinitionId = null,
    int? IntervalWeeks = null,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DayOfWeek>))] DayOfWeek? DueWeekday = null)
{
    internal AutomationAction Action => new(Kind, Text, PlanId, FormDefinitionId, IntervalWeeks, DueWeekday);
}

/// <param name="RunsAt">The time of day the steps run, where the coach is.</param>
public sealed record AutomationInput(
    string Name, bool IsActive, bool StartsForNewClients, TimeOnly RunsAt, IReadOnlyList<AutomationStepInput> Steps);

/// <summary>The plan or form a step uses. A step whose target is null in a response lost it.</summary>
public sealed record AutomationTarget(Guid Id, string NameEn, string? NameAr);

public sealed record AutomationStepResponse(
    Guid Id, int Day, AutomationStepKind Kind, string? Text, Guid? PlanId, Guid? FormDefinitionId,
    int? IntervalWeeks, [property: JsonConverter(typeof(JsonStringEnumConverter<DayOfWeek>))] DayOfWeek? DueWeekday, AutomationTarget? Target);

/// <param name="ClientCount">Clients who are on it now, or wait for their first sign-in.</param>
public sealed record AutomationResponse(
    Guid Id, string Name, bool IsActive, bool StartsForNewClients, TimeOnly RunsAt, int ClientCount,
    IReadOnlyList<AutomationStepResponse> Steps);

public sealed record AutomationStartInput(Guid AutomationId);

public sealed record AutomationRunStepResponse(
    Guid Id, int Day, DateOnly? DueOn, AutomationStepKind Kind, string? Text, int? IntervalWeeks,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DayOfWeek>))] DayOfWeek? DueWeekday,
    AutomationTarget? Target, AutomationStepStatus Status, AutomationProblem? Problem, DateTimeOffset? ClosedAt);

public sealed record AutomationRunResponse(
    Guid Id, Guid AutomationId, string Name, AutomationRunStatus Status, DateOnly? StartedOn, DateTimeOffset CreatedAt,
    DateTimeOffset? EndedAt, IReadOnlyList<AutomationRunStepResponse> Steps);

/// <summary>A step that is due, and whose it is.</summary>
public sealed record DueAutomationStep(Guid RunId, Guid StepId, Guid CoachId);

/// <summary>Puts a client the coach just added on the automatic steps meant for new clients.</summary>
public interface INewClientAutomations
{
    /// <summary>The caller's transaction covers it.</summary>
    Task StartAsync(Client client, CancellationToken cancellationToken);
}

public interface IAutomationRepository
{
    Task<IReadOnlyList<Automation>> ListAsync(CancellationToken cancellationToken);

    /// <summary>A visible automation with its steps (tracked).</summary>
    Task<Automation?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The coach's active automations that start for new clients.</summary>
    Task<IReadOnlyList<Automation>> ListForNewClientsAsync(CancellationToken cancellationToken);

    /// <summary>Clients on each automation now.</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountClientsAsync(CancellationToken cancellationToken);

    /// <summary>The templates (plans without a client) and the published, not archived forms among the IDs.</summary>
    Task<IReadOnlyDictionary<Guid, AutomationTarget>> TargetsAsync(IReadOnlyCollection<AutomationAction> actions, CancellationToken cancellationToken);

    Task<Client?> FindClientAsync(Guid clientId, CancellationToken cancellationToken);

    /// <summary>Whether the client has an active login with a password.</summary>
    Task<bool> HasJoinedAsync(Guid clientId, CancellationToken cancellationToken);

    /// <summary>A client's runs, the newest first.</summary>
    Task<IReadOnlyList<AutomationRun>> ListRunsAsync(Guid clientId, CancellationToken cancellationToken);

    /// <summary>A visible run with its steps (tracked).</summary>
    Task<AutomationRun?> FindRunAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Whether the client is on the automation already.</summary>
    Task<bool> IsOnAsync(Guid clientId, Guid automationId, CancellationToken cancellationToken);

    /// <summary>System work: open runs of clients who were deactivated (tracked).</summary>
    Task<IReadOnlyList<AutomationRun>> ListOfInactiveClientsAsync(CancellationToken cancellationToken);

    /// <summary>System work: waiting runs whose client has a login now (tracked), in workspaces that may write.</summary>
    Task<IReadOnlyList<AutomationRun>> ListReadyToStartAsync(DateOnly today, CancellationToken cancellationToken);

    /// <summary>Due steps of one run, or of every coach whose workspace may write, the oldest first.</summary>
    Task<IReadOnlyList<DueAutomationStep>> ListDueAsync(Guid? runId, DateTimeOffset now, CancellationToken cancellationToken);

    void Add(Automation automation);
    void Add(AutomationRun run);
    void Remove(Automation automation);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
