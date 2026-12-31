using CoachHub.Application.Coaches;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Domain.Automations;
using CoachHub.Domain.Clients;

namespace CoachHub.Application.Automations;

/// <summary>
/// The coach's automatic steps (P31): what happens on which day after a client starts, and the clients who are on them.
/// <see cref="AutomationRunner"/> runs the steps.
/// </summary>
public sealed class AutomationService(
    IAutomationRepository repository, CoachOwnership ownership, AutomationRunner runner, TimeProvider timeProvider) : INewClientAutomations
{
    public const int MaximumAutomations = 50;

    public async Task<IReadOnlyList<AutomationResponse>> ListAsync(CancellationToken cancellationToken)
    {
        var automations = await repository.ListAsync(cancellationToken);
        var counts = await repository.CountClientsAsync(cancellationToken);
        var targets = await repository.TargetsAsync(automations.SelectMany(x => x.Steps).Select(x => x.Action).ToArray(), cancellationToken);
        return automations.Select(x => Map(x, counts.GetValueOrDefault(x.Id), targets)).ToArray();
    }

    public async Task<AutomationResponse> CreateAsync(AutomationInput input, CancellationToken cancellationToken)
    {
        var automation = Automation.Create(ownership.ForNewRecord());
        if ((await repository.ListAsync(cancellationToken)).Count >= MaximumAutomations)
            throw new ConflictException($"You can keep up to {MaximumAutomations} lists of automatic steps. Delete one you no longer use.");
        repository.Add(automation);
        return await SaveAsync(automation, input, cancellationToken);
    }

    /// <summary>Changes the recipe; clients who are on it keep the steps they started with.</summary>
    public async Task<AutomationResponse> UpdateAsync(Guid id, AutomationInput input, CancellationToken cancellationToken) =>
        await SaveAsync(await RequiredAsync(id, cancellationToken), input, cancellationToken);

    /// <summary>Deletes the recipe; clients who are on it finish their steps.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        repository.Remove(await RequiredAsync(id, cancellationToken));
        await repository.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AutomationRunResponse>> RunsAsync(Guid clientId, CancellationToken cancellationToken)
    {
        await ClientAsync(clientId, cancellationToken);
        var runs = await repository.ListRunsAsync(clientId, cancellationToken);
        var targets = await repository.TargetsAsync(runs.SelectMany(x => x.Steps).Select(x => x.Action).ToArray(), cancellationToken);
        return runs.Select(run => Map(run, targets)).ToArray();
    }

    /// <summary>Puts the client on the steps: today is day 1, or the day they set their password if they have no login yet.</summary>
    public async Task StartAsync(Guid clientId, AutomationStartInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var client = await ClientAsync(clientId, cancellationToken);
        if (!client.IsActive) throw new ConflictException("Activate the client before starting automatic steps.");
        var automation = await RequiredAsync(input.AutomationId, cancellationToken);
        if (!automation.IsActive) throw new ConflictException("Switch these automatic steps on before starting them.");
        if (await repository.IsOnAsync(clientId, automation.Id, cancellationToken))
            throw new ConflictException("The client is already on these automatic steps.");
        var now = timeProvider.GetUtcNow();
        var run = AutomationRun.For(automation, client, now);
        if (await repository.HasJoinedAsync(clientId, cancellationToken)) run.Start(now);
        repository.Add(run);
        await repository.SaveChangesAsync(cancellationToken);
        await runner.RunDueAsync(run.Id, cancellationToken);
    }

    public Task StopAsync(Guid clientId, Guid runId, CancellationToken cancellationToken) =>
        ChangeAsync(clientId, runId, (run, now) => run.Stop(now), cancellationToken);

    public Task SkipAsync(Guid clientId, Guid runId, Guid stepId, CancellationToken cancellationToken) =>
        ChangeAsync(clientId, runId, (run, now) => run.Skip(stepId, null, now), cancellationToken, stepId);

    public async Task RetryAsync(Guid clientId, Guid runId, Guid stepId, CancellationToken cancellationToken)
    {
        await ChangeAsync(clientId, runId, (run, now) => run.Retry(stepId, now), cancellationToken, stepId);
        await runner.RunDueAsync(runId, cancellationToken);
    }

    async Task INewClientAutomations.StartAsync(Client client, CancellationToken cancellationToken)
    {
        var automations = await repository.ListForNewClientsAsync(cancellationToken);
        if (automations.Count == 0) return;
        foreach (var automation in automations) repository.Add(AutomationRun.For(automation, client, timeProvider.GetUtcNow()));
        await repository.SaveChangesAsync(cancellationToken);
    }

    private async Task ChangeAsync(
        Guid clientId, Guid runId, Action<AutomationRun, DateTimeOffset> change, CancellationToken cancellationToken, Guid? stepId = null)
    {
        var run = await repository.FindRunAsync(runId, cancellationToken);
        if (run is null || run.ClientId != clientId) throw new NotFoundException("Automatic steps", runId);
        if (stepId is { } id && run.Steps.All(x => x.Id != id)) throw new NotFoundException("Step", id);
        // The client or the clock may have moved on since the coach's screen loaded.
        try { change(run, timeProvider.GetUtcNow()); }
        catch (InvalidOperationException) { throw new ConflictException("This step or list has already moved on. Reload to see where it is."); }
        await repository.SaveChangesAsync(cancellationToken);
    }

    private async Task<AutomationResponse> SaveAsync(Automation automation, AutomationInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var now = timeProvider.GetLocalNow();
        var steps = (input.Steps ?? []).Select(x => (x.Day, x.Action)).ToArray();
        DomainValidation.Run(() => automation.Set(
            input.Name, input.IsActive, input.StartsForNewClients, input.RunsAt, (int)now.Offset.TotalMinutes, steps, now.ToUniversalTime()), "steps");
        var targets = await repository.TargetsAsync(automation.Steps.Select(x => x.Action).ToArray(), cancellationToken);
        foreach (var step in automation.Steps)
        {
            if (step.PlanId is { } plan && !targets.ContainsKey(plan))
                throw Invalid($"Day {step.Day}: choose a plan template of yours that has no client.");
            if (step.FormDefinitionId is { } form && !targets.ContainsKey(form))
                throw Invalid($"Day {step.Day}: choose one of your published forms.");
        }
        await repository.SaveChangesAsync(cancellationToken);
        var counts = await repository.CountClientsAsync(cancellationToken);
        return Map(automation, counts.GetValueOrDefault(automation.Id), targets);
    }

    private static AutomationResponse Map(Automation x, int clients, IReadOnlyDictionary<Guid, AutomationTarget> targets) => new(
        x.Id, x.Name, x.IsActive, x.StartsForNewClients, x.RunsAt, clients,
        x.Steps.OrderBy(step => step.Day).ThenBy(step => step.Order).Select(step => new AutomationStepResponse(
            step.Id, step.Day, step.Kind, step.Text, step.PlanId, step.FormDefinitionId, step.IntervalWeeks, step.DueWeekday,
            Target(step.Action, targets))).ToArray());

    private static AutomationRunResponse Map(AutomationRun x, IReadOnlyDictionary<Guid, AutomationTarget> targets) => new(
        x.Id, x.AutomationId, x.Name, x.Status, x.StartedOn, x.CreatedAt, x.EndedAt,
        x.Steps.OrderBy(step => step.Order).Select(step => new AutomationRunStepResponse(
            step.Id, step.Day, x.StartedOn is null ? null : x.DayOf(step), step.Kind, step.Text, step.IntervalWeeks, step.DueWeekday,
            Target(step.Action, targets), step.Status, step.Problem, step.ClosedAt)).ToArray());

    private static AutomationTarget? Target(AutomationAction action, IReadOnlyDictionary<Guid, AutomationTarget> targets) =>
        (action.PlanId ?? action.FormDefinitionId) is { } id ? targets.GetValueOrDefault(id) : null;

    private async Task<Automation> RequiredAsync(Guid id, CancellationToken cancellationToken) =>
        await repository.FindAsync(id, cancellationToken) ?? throw new NotFoundException("Automatic steps", id);

    private async Task<Client> ClientAsync(Guid id, CancellationToken cancellationToken) =>
        await repository.FindClientAsync(id, cancellationToken) ?? throw new NotFoundException("Client", id);

    private static ValidationException Invalid(string message) => new(new Dictionary<string, string[]> { ["steps"] = [message] });
}
