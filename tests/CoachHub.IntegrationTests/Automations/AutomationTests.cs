using System.Net;
using System.Net.Http.Json;
using CoachHub.Application.Assessments;
using CoachHub.Application.Auth;
using CoachHub.Application.Automations;
using CoachHub.Application.Chat;
using CoachHub.Application.CheckIns;
using CoachHub.Application.Clients;
using CoachHub.Application.Common.Models;
using CoachHub.Application.DietPlanning;
using CoachHub.Application.Notifications;
using CoachHub.Application.SavedPlans;
using CoachHub.Application.WorkoutPlanning;
using CoachHub.Domain.Assessments;
using CoachHub.Domain.Auditing;
using CoachHub.Domain.Automations;
using CoachHub.Domain.Common;
using CoachHub.Domain.Communications;
using CoachHub.Infrastructure.Persistence;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.Automations;

/// <summary>P31 on SQL Server: a coach's automatic steps do on their day what the coach would do by hand, once.</summary>
public sealed class AutomationTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [Fact]
    public async Task A_new_client_goes_through_every_kind_of_step_from_the_day_they_join()
    {
        var s = await SetUpAsync();
        var diet = await DietTemplateAsync(s);
        var workout = await ReadAsync<WorkoutPlanResponse>(await s.Coach.PostAsJsonAsync("/api/v1/workout-plans", new WorkoutPlanInput(
            "Starter gym " + s.Tag, null, null, [], [new(Guid.NewGuid(), "Day", null, null, null, 0, [])], null, null, PlanRevisionStatus.Draft)));
        var intake = await FormAsync(s, AssessmentFormType.InitialAssessment);
        var weekly = await FormAsync(s, AssessmentFormType.CheckIn);
        var automation = await CreateAsync(s,
            Message(1, "Welcome {name}!"), new(1, AutomationStepKind.AskForm, FormDefinitionId: intake),
            new(1, AutomationStepKind.GiveDietPlan, PlanId: diet), new(1, AutomationStepKind.GiveWorkoutPlan, PlanId: workout.Id),
            new(2, AutomationStepKind.StartCheckIns, FormDefinitionId: weekly, IntervalWeeks: 2, DueWeekday: DayOfWeek.Friday));
        Assert.Equal("Starter " + s.Tag, automation.Steps[2].Target!.NameEn);

        // Nothing happens while the client has no login.
        var client = await AddClientAsync(s);
        await PassAsync();
        var run = Assert.Single(await RunsAsync(s, client.Id));
        Assert.Equal((AutomationRunStatus.Waiting, 1), (run.Status, Assert.Single(await ListAsync(s)).ClientCount));

        var portal = (await factory.CreateSignedInAccountAsync(AuthRoles.Client, s.CoachId, client.Id)).Http;
        await PassAsync();
        await PassAsync();

        run = Assert.Single(await RunsAsync(s, client.Id));
        Assert.Equal((AutomationRunStatus.Running, Today), (run.Status, run.StartedOn));
        Assert.Equal([.. Enumerable.Repeat(AutomationStepStatus.Done, 4), AutomationStepStatus.Pending], run.Steps.Select(x => x.Status));
        var message = Assert.Single((await portal.GetFromJsonAsync<MyChatResponse>("/api/v1/me/chat"))!.Current.Messages.Items);
        Assert.Equal(($"Welcome {client.Name}!", Domain.Chat.ChatParticipant.Coach), (message.Text, message.Sender));
        var inbox = await InboxAsync(portal);
        Assert.Equal($"/app/forms/{intake}", Assert.Single(inbox, x => x.Event == NotificationEvent.FormRequested).Link);
        Assert.Single(inbox, x => x.Event == NotificationEvent.NewDiet);
        Assert.Single(inbox, x => x.Event == NotificationEvent.NewWorkout);

        // The client's plans are active copies from today with the template's length; the templates stay as they were.
        var plans = (await s.Coach.GetFromJsonAsync<PagedResult<SavedPlanSummary>>($"/api/v1/saved-plans?clientId={client.Id}"))!.Items;
        var copy = Assert.Single(plans, x => x.PlanType == SavedPlanType.Diet);
        Assert.Equal((PlanRevisionStatus.Active, Today, Today.AddDays(27)), (copy.VersionStatus!.Value, copy.StartDate!.Value, copy.EndDate!.Value));
        Assert.Equal(PlanRevisionStatus.Active, Assert.Single(plans, x => x.PlanType == SavedPlanType.Workout).VersionStatus);
        Assert.Null((await s.Coach.GetFromJsonAsync<DietPlanResponse>($"/api/v1/diet-plans/{diet}"))!.ClientId);

        // The next day the check-ins start, and the list is finished.
        await ShiftAsync(run.Id, -1);
        await PassAsync();
        run = Assert.Single(await RunsAsync(s, client.Id));
        Assert.Equal((AutomationRunStatus.Finished, 0), (run.Status, Assert.Single(await ListAsync(s)).ClientCount));
        var schedule = (await s.Coach.GetFromJsonAsync<CheckInScheduleResponse>($"/api/v1/clients/{client.Id}/check-in-schedule"))!;
        Assert.Equal((weekly, 2, DayOfWeek.Friday, Today.AddDays(1)), (schedule.FormDefinitionId, schedule.IntervalWeeks, schedule.DueWeekday, schedule.StartsOn));

        // The trail says that the system did it, in this coach's workspace, for this client.
        using var scope = factory.Services.CreateScope();
        var trail = await scope.ServiceProvider.GetRequiredService<CoachHubDbContext>().Set<AuditEntry>()
            .Where(x => x.EntityType == nameof(AutomationRunStep) && x.ClientId == client.Id && x.Operation == AuditOperation.Update).ToArrayAsync();
        Assert.NotEmpty(trail);
        Assert.All(trail, x => Assert.Equal((AuditActorKind.System, s.CoachId), (x.ActorKind, x.CoachId!.Value)));
    }

    [Fact]
    public async Task A_coach_starts_skips_and_stops_the_steps_of_one_client()
    {
        var s = await SetUpAsync();
        var client = await AddClientAsync(s);
        var portal = (await factory.CreateSignedInAccountAsync(AuthRoles.Client, s.CoachId, client.Id)).Http;
        var automation = await CreateAsync(s, Message(1, "First"), Message(5, "Second"), Message(9, "Third"));
        var path = $"/api/v1/clients/{client.Id}/automations";
        (await s.Coach.PostAsJsonAsync(path, new AutomationStartInput(automation.Id))).EnsureSuccessStatusCode();

        // The first message is there when the answer comes, not ten minutes later.
        Assert.Equal(["First"], await MessagesAsync(portal));
        Assert.Equal(HttpStatusCode.Conflict, (await s.Coach.PostAsJsonAsync(path, new AutomationStartInput(automation.Id))).StatusCode);

        // Changing or deleting the recipe leaves the client's steps alone.
        (await s.Coach.PutAsJsonAsync($"/api/v1/automations/{automation.Id}", Input(Message(1, "Changed")))).EnsureSuccessStatusCode();
        (await s.Coach.DeleteAsync($"/api/v1/automations/{automation.Id}")).EnsureSuccessStatusCode();
        var run = Assert.Single(await RunsAsync(s, client.Id));
        var second = $"{path}/{run.Id}/steps/{run.Steps[1].Id}";
        (await s.Coach.PostAsync($"{second}/skip", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await s.Coach.PostAsync($"{second}/skip", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await s.Coach.PostAsync($"{second}/retry", null)).StatusCode);
        (await s.Coach.PostAsync($"{path}/{run.Id}/stop", null)).EnsureSuccessStatusCode();
        await ShiftAsync(run.Id, -8);
        await PassAsync();
        Assert.Equal(["First"], await MessagesAsync(portal));
        Assert.Equal(AutomationRunStatus.Stopped, Assert.Single(await RunsAsync(s, client.Id)).Status);
    }

    [Fact]
    public async Task A_step_that_cannot_run_tells_the_coach_and_can_be_tried_again()
    {
        var s = await SetUpAsync();
        var client = await AddClientAsync(s);
        await factory.CreateSignedInAccountAsync(AuthRoles.Client, s.CoachId, client.Id);
        var form = await FormAsync(s, AssessmentFormType.UpdateAssessment);
        var automation = await CreateAsync(s, new AutomationStepInput(2, AutomationStepKind.AskForm, FormDefinitionId: form), Message(20, "Late"), Message(30, "On time"));
        (await s.Coach.PostAsJsonAsync($"/api/v1/clients/{client.Id}/automations", new AutomationStartInput(automation.Id))).EnsureSuccessStatusCode();
        var run = Assert.Single(await RunsAsync(s, client.Id));
        await ArchiveAsync(form, true);
        await ShiftAsync(run.Id, -1);
        await PassAsync();

        var step = Assert.Single(await RunsAsync(s, client.Id)).Steps[0];
        Assert.Equal((AutomationStepStatus.Failed, AutomationProblem.FormUnavailable, null), (step.Status, step.Problem, step.Target));
        Assert.Null(Assert.Single(await ListAsync(s)).Steps[0].Target);
        Assert.Contains(client.Name, Assert.Single(await InboxAsync(s.Coach), x => x.Event == NotificationEvent.AutomationProblem).Title);

        await ArchiveAsync(form, false);
        (await s.Coach.PostAsync($"/api/v1/clients/{client.Id}/automations/{run.Id}/steps/{step.Id}/retry", null)).EnsureSuccessStatusCode();
        Assert.Equal(AutomationStepStatus.Done, Assert.Single(await RunsAsync(s, client.Id)).Steps[0].Status);

        // A step missed by more than a week is left out; the later one still runs.
        await ShiftAsync(run.Id, -28);
        await PassAsync();
        run = Assert.Single(await RunsAsync(s, client.Id));
        Assert.Equal((AutomationStepStatus.Skipped, AutomationProblem.TooLate), (run.Steps[1].Status, run.Steps[1].Problem!.Value));
        Assert.Equal((AutomationStepStatus.Done, AutomationRunStatus.Finished), (run.Steps[2].Status, run.Status));
    }

    [Fact]
    public async Task Coaches_stay_apart_and_a_step_uses_only_the_coachs_own_templates_and_forms()
    {
        var s = await SetUpAsync();
        var other = await SetUpAsync();
        var client = await AddClientAsync(s);
        var automation = await CreateAsync(s, Message(1, "Mine"));
        Assert.Empty(await ListAsync(other));
        Assert.Equal(HttpStatusCode.NotFound, (await other.Coach.PutAsJsonAsync($"/api/v1/automations/{automation.Id}", Input(Message(1, "x")))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Coach.DeleteAsync($"/api/v1/automations/{automation.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Coach.GetAsync($"/api/v1/clients/{client.Id}/automations")).StatusCode);
        var theirs = await AddClientAsync(other);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Coach.PostAsJsonAsync($"/api/v1/clients/{theirs.Id}/automations", new AutomationStartInput(automation.Id))).StatusCode);

        var diet = await DietTemplateAsync(s);
        AutomationStepInput[] refused =
        [
            new(3, AutomationStepKind.GiveWorkoutPlan, PlanId: diet), new(3, AutomationStepKind.AskForm, FormDefinitionId: Guid.NewGuid()),
            new(3, AutomationStepKind.AskForm, FormDefinitionId: await FormAsync(s, AssessmentFormType.CheckIn)), Message(0, "x"), Message(1, " ")
        ];
        foreach (var step in refused)
            Assert.Equal(HttpStatusCode.BadRequest, (await s.Coach.PostAsJsonAsync("/api/v1/automations", Input(step))).StatusCode);
        var stolen = await other.Coach.PostAsJsonAsync("/api/v1/automations", Input(new AutomationStepInput(3, AutomationStepKind.GiveDietPlan, PlanId: diet)));
        Assert.Contains("Day 3: choose a plan template of yours", await stolen.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Steps_wait_for_a_switched_off_coach_and_end_with_a_deactivated_client()
    {
        var s = await SetUpAsync();
        var client = await AddClientAsync(s);
        var portal = (await factory.CreateSignedInAccountAsync(AuthRoles.Client, s.CoachId, client.Id)).Http;
        var automation = await CreateAsync(s, Message(2, "Tomorrow"), Message(3, "Later"));
        (await s.Coach.PostAsJsonAsync($"/api/v1/clients/{client.Id}/automations", new AutomationStartInput(automation.Id))).EnsureSuccessStatusCode();
        var run = Assert.Single(await RunsAsync(s, client.Id));
        await ShiftAsync(run.Id, -1);
        await SetCoachActiveAsync(s, false);
        await PassAsync();
        Assert.Empty(await MessagesAsync(portal));
        await SetCoachActiveAsync(s, true);
        // Two passes at once, as when the host overlaps two processes: the message goes out once.
        await Task.WhenAll(PassAsync(), PassAsync());
        Assert.Equal(["Tomorrow"], await MessagesAsync(portal));

        (await s.Coach.PutAsJsonAsync($"/api/v1/clients/{client.Id}", new ClientUpdateInput(client.Name, null, null, false))).EnsureSuccessStatusCode();
        await ShiftAsync(run.Id, -2);
        await PassAsync();
        run = Assert.Single(await RunsAsync(s, client.Id));
        Assert.Equal((AutomationRunStatus.Stopped, AutomationStepStatus.Pending), (run.Status, run.Steps[1].Status));
    }

    [Fact]
    public async Task Handing_the_client_over_ends_the_steps_of_the_previous_coach()
    {
        var s = await SetUpAsync();
        var client = await AddClientAsync(s);
        var portal = (await factory.CreateSignedInAccountAsync(AuthRoles.Client, s.CoachId, client.Id)).Http;
        var automation = await CreateAsync(s, Message(5, "From the old coach"));
        (await s.Coach.PostAsJsonAsync($"/api/v1/clients/{client.Id}/automations", new AutomationStartInput(automation.Id))).EnsureSuccessStatusCode();
        var toId = await factory.CreateCoachAsync();
        var to = await factory.CreateSignedInAccountAsync(AuthRoles.Coach, toId);
        var offer = await ReadAsync<HandoverResponse>(await s.Coach.PostAsJsonAsync($"/api/v1/clients/{client.Id}/handover", new HandoverOfferInput(to.Email, null)));
        (await portal.PostAsync($"/api/v1/me/handovers/{offer.Id}/accept", null)).EnsureSuccessStatusCode();
        (await to.Http.PostAsync($"/api/v1/handovers/{offer.Id}/accept", null)).EnsureSuccessStatusCode();

        Assert.Empty((await to.Http.GetFromJsonAsync<AutomationRunResponse[]>($"/api/v1/clients/{client.Id}/automations"))!);
        Assert.Equal(0, Assert.Single(await ListAsync(s)).ClientCount);
    }

    private sealed record Setup(HttpClient Coach, Guid CoachId, string Tag);

    private async Task<Setup> SetUpAsync()
    {
        var coachId = await factory.CreateCoachAsync();
        return new((await factory.CreateSignedInAccountAsync(AuthRoles.Coach, coachId)).Http, coachId, Guid.NewGuid().ToString("N")[..6]);
    }

    private static AutomationStepInput Message(int day, string text) => new(day, AutomationStepKind.SendMessage, text);

    private static AutomationInput Input(params AutomationStepInput[] steps) => new("Onboarding", true, true, TimeOnly.MinValue, steps);

    private static async Task<AutomationResponse> CreateAsync(Setup s, params AutomationStepInput[] steps) =>
        await ReadAsync<AutomationResponse>(await s.Coach.PostAsJsonAsync("/api/v1/automations", Input(steps)));

    private static async Task<ClientResponse> AddClientAsync(Setup s) => await ReadAsync<ClientResponse>(
        await s.Coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Mona " + Guid.NewGuid().ToString("N")[..6], null, null, null)));

    private static async Task<Guid> DietTemplateAsync(Setup s) => (await ReadAsync<DietPlanResponse>(await s.Coach.PostAsJsonAsync("/api/v1/diet-plans",
        new DietPlanInput("Starter " + s.Tag, null, null, [], [new(Guid.NewGuid(), "Standard", null, 0, true, null, [new(Guid.NewGuid(), "Breakfast", null, 0, null, [])], [])],
            StartDate: Today.AddDays(-100), EndDate: Today.AddDays(-73), Status: PlanRevisionStatus.Draft)))).Id;

    private static async Task<Guid> FormAsync(Setup s, AssessmentFormType type)
    {
        var form = await ReadAsync<FormVersionResponse>(await s.Coach.PostAsJsonAsync("/api/v1/assessment-forms", new CreateFormInput($"{type} {s.Tag}", type)));
        (await s.Coach.PostAsJsonAsync($"/api/v1/assessment-forms/{form.DefinitionId}/questions",
            new QuestionInput(null, "Energy", QuestionType.Number, true, 0, [], null))).EnsureSuccessStatusCode();
        (await s.Coach.PostAsync($"/api/v1/assessment-forms/{form.DefinitionId}/publish", null)).EnsureSuccessStatusCode();
        return form.DefinitionId;
    }

    private static async Task<IReadOnlyList<AutomationResponse>> ListAsync(Setup s) => (await s.Coach.GetFromJsonAsync<AutomationResponse[]>("/api/v1/automations"))!;

    private static async Task<IReadOnlyList<AutomationRunResponse>> RunsAsync(Setup s, Guid clientId) =>
        (await s.Coach.GetFromJsonAsync<AutomationRunResponse[]>($"/api/v1/clients/{clientId}/automations"))!;

    private static async Task<IReadOnlyList<InboxItem>> InboxAsync(HttpClient http) => (await http.GetFromJsonAsync<PagedResult<InboxItem>>("/api/v1/inbox"))!.Items;

    private static async Task<string[]> MessagesAsync(HttpClient portal) =>
        (await portal.GetFromJsonAsync<MyChatResponse>("/api/v1/me/chat"))!.Current.Messages.Items.Select(x => x.Text!).ToArray();

    private async Task PassAsync()
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AutomationRunner>().RunAsync(CancellationToken.None);
    }

    /// <summary>Moves the clock forward for one run, by moving its due times back.</summary>
    private Task ShiftAsync(Guid runId, int days) => DataAsync(db => db.Set<AutomationRunStep>().Where(x => x.AutomationRunId == runId && x.DueAt != null)
        .ExecuteUpdateAsync(x => x.SetProperty(step => step.DueAt, step => step.DueAt!.Value.AddDays(days))));

    private Task ArchiveAsync(Guid form, bool archived) => DataAsync(db => db.Set<FormDefinition>().Where(x => x.Id == form)
        .ExecuteUpdateAsync(x => x.SetProperty(item => item.IsArchived, archived)));

    private Task SetCoachActiveAsync(Setup s, bool active) => DataAsync(db => db.Set<Domain.Coaches.Coach>().Where(x => x.Id == s.CoachId)
        .ExecuteUpdateAsync(x => x.SetProperty(coach => coach.IsActive, active)));

    private async Task DataAsync(Func<CoachHubDbContext, Task> work)
    {
        using var scope = factory.Services.CreateScope();
        await work(scope.ServiceProvider.GetRequiredService<CoachHubDbContext>());
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
