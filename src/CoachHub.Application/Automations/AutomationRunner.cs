using CoachHub.Application.Assessments;
using CoachHub.Application.Chat;
using CoachHub.Application.CheckIns;
using CoachHub.Application.Common;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Tenancy;
using CoachHub.Application.DietPlanning;
using CoachHub.Application.Notifications;
using CoachHub.Application.WorkoutPlanning;
using CoachHub.Domain.Automations;
using CoachHub.Domain.Chat;
using CoachHub.Domain.Clients;
using CoachHub.Domain.Communications;
using Microsoft.Extensions.Logging;

namespace CoachHub.Application.Automations;

/// <summary>
/// Runs automatic steps that are due (P31), from the background pass or right after the coach starts them. Each step
/// runs on its own as its coach (<see cref="ISystemWork.RunAsCoachAsync"/>), so it does what the coach's own request
/// would do, inside their tenant.
/// </summary>
public sealed class AutomationRunner(
    IAutomationRepository repository, IRecipientDirectory directory, ISystemWork systemWork, TimeProvider timeProvider,
    ILogger<AutomationRunner> logger)
{
    /// <summary>The background pass: ends runs of deactivated clients, starts those whose client joined, then runs due steps.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        foreach (var run in await repository.ListOfInactiveClientsAsync(cancellationToken)) run.Stop(now);
        foreach (var run in await repository.ListReadyToStartAsync(DateOnly.FromDateTime(now.UtcDateTime), cancellationToken)) run.Start(now);
        await repository.SaveChangesAsync(cancellationToken);
        await RunDueAsync(null, cancellationToken);
    }

    /// <summary>Runs the due steps of one run, or of every run.</summary>
    public async Task RunDueAsync(Guid? runId, CancellationToken cancellationToken)
    {
        var accounts = new Dictionary<Guid, Guid?>();
        foreach (var due in await repository.ListDueAsync(runId, timeProvider.GetUtcNow(), cancellationToken))
        {
            if (!accounts.TryGetValue(due.CoachId, out var userId))
                accounts[due.CoachId] = userId = (await directory.CoachAsync(due.CoachId, cancellationToken)).FirstOrDefault()?.UserId;
            if (userId is not { } coachUser) continue;
            Task<bool> Step(Func<AutomationStepWork, Task<bool>> work) => systemWork.RunAsCoachAsync(due.CoachId, coachUser, work);
            try
            {
                await Step(x => x.RunAsync(due, cancellationToken));
            }
            catch (ConflictException)
            {
                // Something else changed the same rows at that moment; the next pass tries again.
                logger.LogInformation("Automatic step {Step} waits for the next pass.", due.StepId);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Automatic step {Step} failed.", due.StepId);
                await FailAsync(() => Step(x => x.FailAsync(due, cancellationToken)), due);
            }
        }
    }

    // One step that can't even be marked must not hold up the others.
    private async Task FailAsync(Func<Task> fail, DueAutomationStep due)
    {
        try { await fail(); }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Automatic step {Step} could not be marked as failed.", due.StepId);
        }
    }
}

/// <summary>One automatic step, in its own scope as its coach.</summary>
public sealed class AutomationStepWork(
    IAutomationRepository repository,
    IFormRepository forms,
    ChatService chat,
    DietPlanService dietPlans,
    WorkoutPlanService workoutPlans,
    CheckInService checkIns,
    NotificationCenter notifications,
    ITransactionRunner transactions,
    TimeProvider timeProvider)
{
    public async Task<bool> RunAsync(DueAutomationStep due, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (await PendingAsync(due, cancellationToken) is not var (run, step)) return false;
        if (step.DueAt < now.AddDays(-AutomationRun.LateDays)) return await SkipAsync(run, step, AutomationProblem.TooLate, cancellationToken);
        var client = await repository.FindClientAsync(run.ClientId, cancellationToken);
        if (client is not { IsActive: true }) return false;
        var target = (await repository.TargetsAsync([step.Action], cancellationToken)).Values.SingleOrDefault();
        if (step.PlanId is not null && target is null) return await FailAsync(run, step, AutomationProblem.PlanMissing, cancellationToken);
        if (step.FormDefinitionId is not null && target is null) return await FailAsync(run, step, AutomationProblem.FormUnavailable, cancellationToken);
        if (step.Kind == AutomationStepKind.AskForm &&
            (await forms.FindDefinitionAsync(target!.Id, cancellationToken))?.FormType == Domain.Assessments.AssessmentFormType.InitialAssessment &&
            await forms.HasInitialSubmissionAsync(client.Id, cancellationToken))
            return await SkipAsync(run, step, AutomationProblem.AlreadyAnswered, cancellationToken);

        await transactions.RunAsync(async token =>
        {
            // Marked first: its row version lets only one process do the work, and a failure takes the mark back.
            run.Complete(step.Id, now);
            await repository.SaveChangesAsync(token);
            await DoAsync(run, step, client, target, token);
        }, cancellationToken);
        return true;
    }

    public async Task<bool> FailAsync(DueAutomationStep due, CancellationToken cancellationToken) =>
        await PendingAsync(due, cancellationToken) is var (run, step) && await FailAsync(run, step, AutomationProblem.Unexpected, cancellationToken);

    private async Task DoAsync(AutomationRun run, AutomationRunStep step, Client client, AutomationTarget? target, CancellationToken cancellationToken)
    {
        switch (step.Kind)
        {
            case AutomationStepKind.SendMessage:
                var text = step.Text!.Replace(AutomationAction.NamePlaceholder, client.Name, StringComparison.OrdinalIgnoreCase);
                await chat.SendAsync(client.Id, new ChatSendInput(text, null), ChatParticipant.Coach, cancellationToken);
                break;
            case AutomationStepKind.AskForm:
                await notifications.NotifyClientAsync(new EventNotice(NotificationEvent.FormRequested, run.CoachId, client.Id,
                    NoticeText.Of("notice.formRequested.title"), NoticeText.Of("notice.formRequested.body", target!.NameEn),
                    $"/app/forms/{target.Id}", $"automation:{step.Id}"), cancellationToken);
                break;
            case AutomationStepKind.GiveDietPlan:
                await dietPlans.GiveCopyAsync(target!.Id, client.Id, run.DayOf(step), cancellationToken);
                break;
            case AutomationStepKind.GiveWorkoutPlan:
                await workoutPlans.GiveCopyAsync(target!.Id, client.Id, run.DayOf(step), cancellationToken);
                break;
            case AutomationStepKind.StartCheckIns:
                await checkIns.SetScheduleAsync(client.Id,
                    new CheckInScheduleInput(target!.Id, step.IntervalWeeks!.Value, step.DueWeekday!.Value, run.DayOf(step)), cancellationToken);
                break;
            default:
                throw new InvalidOperationException($"Unknown automatic step {step.Kind}.");
        }
    }

    private async Task<(AutomationRun Run, AutomationRunStep Step)?> PendingAsync(DueAutomationStep due, CancellationToken cancellationToken)
    {
        var run = await repository.FindRunAsync(due.RunId, cancellationToken);
        var step = run is { Status: AutomationRunStatus.Running } ? run.Steps.FirstOrDefault(x => x.Id == due.StepId) : null;
        return step is { Status: AutomationStepStatus.Pending } ? (run!, step) : null;
    }

    private async Task<bool> SkipAsync(AutomationRun run, AutomationRunStep step, AutomationProblem reason, CancellationToken cancellationToken)
    {
        run.Skip(step.Id, reason, timeProvider.GetUtcNow());
        await repository.SaveChangesAsync(cancellationToken);
        return false;
    }

    /// <summary>Marks the step failed and tells the coach, who can fix the cause and try again.</summary>
    private async Task<bool> FailAsync(AutomationRun run, AutomationRunStep step, AutomationProblem problem, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var client = await repository.FindClientAsync(run.ClientId, cancellationToken);
        run.Fail(step.Id, problem, now);
        await repository.SaveChangesAsync(cancellationToken);
        await notifications.NotifyCoachAsync(new EventNotice(NotificationEvent.AutomationProblem, run.CoachId, run.ClientId,
            NoticeText.Of("notice.automationProblem.title", client?.Name), NoticeText.Of("notice.automationProblem.body", run.Name, step.Day),
            $"/clients/{run.ClientId}?tab=automations", $"automation:{step.Id}:{now:yyyyMMddHHmm}"), cancellationToken);
        return false;
    }
}
