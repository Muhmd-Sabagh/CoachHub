using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CoachHub.Application.Adherence;
using CoachHub.Application.Assessments;
using CoachHub.Application.Auth;
using CoachHub.Application.CheckIns;
using CoachHub.Application.Clients;
using CoachHub.Application.Common.Models;
using CoachHub.Application.Exports;
using CoachHub.Application.Media;
using CoachHub.Application.Progress;
using CoachHub.Domain.Assessments;
using CoachHub.Domain.CheckIns;
using CoachHub.Domain.Clients;
using CoachHub.Domain.Progress;
using CoachHub.Infrastructure.Persistence;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Me;
using CoachHub.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.CheckIns;

/// <summary>
/// P12 on SQL Server: check-in forms with metric-bound questions (§28), schedules and due dates, the coach's review
/// (§29), adherence (§30) and the computed client status (§39), with tenant isolation (§62) and transfer (D7).
/// </summary>
public sealed class CheckInWorkflowTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [Fact]
    public async Task A_check_in_records_metrics_and_goes_through_the_review()
    {
        var setup = await SetUpAsync();
        var portal = setup.Portal;
        var formsPath = $"/api/v1/me/forms/{setup.Form.DefinitionId}";

        // Not scheduled yet: the client is not offered the check-in and cannot submit it.
        Assert.DoesNotContain((await portal.GetFromJsonAsync<MyFormsResponse>("/api/v1/me/forms"))!.EligibleForms, x => x.Id == setup.Form.DefinitionId);
        Assert.Equal(HttpStatusCode.Conflict, (await portal.PostAsJsonAsync($"{formsPath}/submissions", Answers(setup, 81.5m, null))).StatusCode);

        // Only an active, published check-in form of the coach can be scheduled.
        Assert.Equal(HttpStatusCode.BadRequest, (await setup.Coach.PutAsJsonAsync(SchedulePath(setup),
            new CheckInScheduleInput(setup.InitialForm.DefinitionId, 1, Today.AddDays(2).DayOfWeek))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await setup.Coach.PutAsJsonAsync(SchedulePath(setup),
            new CheckInScheduleInput(setup.Form.DefinitionId, 3, Today.AddDays(2).DayOfWeek))).StatusCode);
        var schedule = await ReadAsync<CheckInScheduleResponse>(await setup.Coach.PutAsJsonAsync(SchedulePath(setup),
            new CheckInScheduleInput(setup.Form.DefinitionId, 1, Today.AddDays(2).DayOfWeek, Today)));
        Assert.Equal((Today.AddDays(2), CheckInDueState.Pending, Today.AddDays(-1)), (schedule.NextDueOn!.Value, schedule.State!.Value, schedule.OpensOn!.Value));

        // Open: offered, and a bad measure fails before anything is stored (D3).
        Assert.Contains((await portal.GetFromJsonAsync<MyFormsResponse>("/api/v1/me/forms"))!.EligibleForms, x => x.Id == setup.Form.DefinitionId);
        var form = (await portal.GetFromJsonAsync<FormVersionResponse>(formsPath))!;
        Assert.Equal(QuestionMetric.WeightKg, form.Questions.Single(x => x.Id == setup.WeightQuestion).Metric);
        Assert.Equal(HttpStatusCode.BadRequest, (await portal.PostAsJsonAsync($"{formsPath}/submissions", Answers(setup, 5m, null))).StatusCode);
        Assert.Empty((await portal.GetFromJsonAsync<MyCheckInsResponse>("/api/v1/me/check-ins"))!.History);

        var photo = await UploadAsync(portal);
        (await portal.PostAsJsonAsync($"{formsPath}/submissions", Answers(setup, 81.5m, photo.Id))).EnsureSuccessStatusCode();
        var mine = (await portal.GetFromJsonAsync<MyCheckInsResponse>("/api/v1/me/check-ins"))!;
        var checkIn = Assert.Single(mine.History);
        Assert.Equal((Today.AddDays(2), false, CheckInStatus.AwaitingReview), (checkIn.DueOn, checkIn.IsLate, checkIn.Status));
        Assert.Equal(Today.AddDays(9), mine.Schedule!.NextDueOn);
        Assert.Equal(CheckInDueState.Upcoming, mine.Schedule.State);
        Assert.DoesNotContain((await portal.GetFromJsonAsync<MyFormsResponse>("/api/v1/me/forms"))!.EligibleForms, x => x.Id == setup.Form.DefinitionId);
        Assert.Equal(HttpStatusCode.Conflict, (await portal.PostAsJsonAsync($"{formsPath}/submissions", Answers(setup, 81m, null))).StatusCode);

        // The bound answers became typed entries: a weigh-in and a front progress photo.
        var body = (await portal.GetFromJsonAsync<BodyProgressResponse>($"/api/v1/me/progress/body?from={Today.AddDays(-6):yyyy-MM-dd}&to={Today:yyyy-MM-dd}"))!;
        Assert.Equal(81.5m, body.Weight.Summary.Current!.Value);
        var progressPhoto = Assert.Single((await portal.GetFromJsonAsync<ProgressPhotoResponse[]>("/api/v1/me/progress/photos"))!);
        Assert.Equal((PhotoPose.Front, photo.Id), (progressPhoto.Pose, progressPhoto.MediaId));

        // The coach sees it waiting; the client needs review (§39).
        Assert.Equal(ClientStatus.NeedsReview, (await ClientAsync(setup)).Status);
        var waiting = (await setup.Coach.GetFromJsonAsync<PagedResult<CheckInSummary>>($"/api/v1/check-ins?status=AwaitingReview&clientId={setup.ClientId}"))!;
        Assert.Equal(checkIn.Id, Assert.Single(waiting.Items).Id);
        var needsReview = (await setup.Coach.GetFromJsonAsync<PagedResult<ClientResponse>>("/api/v1/clients?status=NeedsReview&pageSize=100"))!;
        Assert.Contains(needsReview.Items, x => x.Id == setup.ClientId);

        // Review: private notes, request changes (a message is required), resubmit, approve with feedback.
        var path = $"/api/v1/check-ins/{checkIn.Id}";
        var detail = await ReadAsync<CheckInDetail>(await setup.Coach.PutAsJsonAsync($"{path}/notes", new CheckInNotesInput("Private: watch the knee")));
        Assert.Equal((3, "Private: watch the knee"), (detail.Answers.Count, detail.PrivateNotes));
        Assert.Equal(HttpStatusCode.BadRequest, (await setup.Coach.PostAsJsonAsync($"{path}/request-changes", new CheckInReviewInput(null))).StatusCode);
        detail = await ReadAsync<CheckInDetail>(await setup.Coach.PostAsJsonAsync($"{path}/request-changes", new CheckInReviewInput("Please add comments.")));
        Assert.Equal(CheckInStatus.ChangesRequested, detail.CheckIn.Status);
        Assert.Equal(ClientStatus.OnTrack, (await ClientAsync(setup)).Status);

        var raw = await portal.GetStringAsync("/api/v1/me/check-ins");
        Assert.DoesNotContain("watch the knee", raw);
        mine = JsonSerializer.Deserialize<MyCheckInsResponse>(raw, Json)!;
        Assert.Equal(checkIn.Id, mine.ResubmitCheckInId);
        Assert.Equal("Please add comments.", Assert.Single(mine.History[0].Replies).Text);
        Assert.Contains((await portal.GetFromJsonAsync<MyFormsResponse>("/api/v1/me/forms"))!.EligibleForms, x => x.Id == setup.Form.DefinitionId);
        (await portal.PostAsJsonAsync($"{formsPath}/submissions", Answers(setup, 81.4m, null, "Feeling good"))).EnsureSuccessStatusCode();
        var resubmitted = await portal.GetFromJsonAsync<MyCheckInResponse>($"/api/v1/me/check-ins/{checkIn.Id}");
        Assert.Equal((CheckInStatus.AwaitingReview, 2), (resubmitted!.Status, resubmitted.Submissions.Count));
        Assert.Contains(resubmitted.Answers, x => x.ValueJson.Contains("Feeling good"));

        detail = await ReadAsync<CheckInDetail>(await setup.Coach.PostAsJsonAsync($"{path}/approve", new CheckInReviewInput("Great week!")));
        Assert.Equal((CheckInStatus.Approved, 2, 2), (detail.CheckIn.Status, detail.Replies.Count, detail.Submissions.Count));
        Assert.Equal(ClientStatus.OnTrack, (await ClientAsync(setup)).Status);
        detail = await ReadAsync<CheckInDetail>(await setup.Coach.PostAsJsonAsync($"{path}/replies", new CheckInReplyInput("Keep it up.")));
        Assert.Equal(3, detail.Replies.Count);

        // The dashboard (§37) shows the latest check-in and the coach's latest feedback.
        var dashboard = (await portal.GetFromJsonAsync<ProgressDashboardResponse>(
            $"/api/v1/me/progress/dashboard?from={Today.AddDays(-6):yyyy-MM-dd}&to={Today:yyyy-MM-dd}"))!;
        Assert.Equal((checkIn.Id, "Keep it up."), (dashboard.CheckIn.Latest!.Id, dashboard.CheckIn.LatestFeedback!.Text));
    }

    [Fact]
    public async Task The_review_compares_a_check_in_with_the_previous_one()
    {
        var setup = await SetUpAsync();
        var portal = setup.Portal;
        var formPath = $"/api/v1/assessment-forms/{setup.Form.DefinitionId}";
        (await setup.Coach.PutAsJsonAsync(SchedulePath(setup), new CheckInScheduleInput(setup.Form.DefinitionId, 1, Today.DayOfWeek, Today))).EnsureSuccessStatusCode();
        (await portal.PostAsJsonAsync($"/api/v1/me/forms/{setup.Form.DefinitionId}/submissions", Answers(setup, 82m, null, "Tired"))).EnsureSuccessStatusCode();
        var first = Assert.Single((await portal.GetFromJsonAsync<MyCheckInsResponse>("/api/v1/me/check-ins"))!.History);
        // On the first check-in there is nothing to compare with but the weigh-ins.
        var context = await ContextAsync(first.Id);
        Assert.Equal((null, null, null, null), (context.PreviousCheckInId, context.PreviousCheckInOn, context.Weight.ChangeSincePrevious, context.Adherence));
        Assert.Equal([new SeriesPoint(Today, 82m)], context.Weight.Points);
        Assert.Empty(context.PreviousAnswers);

        // Answers come in the order of the form, not of the alphabet.
        var detail = (await setup.Coach.GetFromJsonAsync<CheckInDetail>($"/api/v1/check-ins/{first.Id}"))!;
        Assert.Equal(["Current weight (kg)", "Energy (1–10)", "Comments"], detail.Answers.Select(x => x.QuestionText));

        // A week passes, and the coach rewords a question and moves it up in a new version of the form.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoachHubDbContext>();
            await db.Set<CheckIn>().IgnoreQueryFilters().Where(x => x.Id == first.Id).ExecuteUpdateAsync(x => x
                .SetProperty(checkIn => checkIn.DueOn, Today.AddDays(-7)).SetProperty(checkIn => checkIn.SubmittedAt, DateTimeOffset.UtcNow.AddDays(-7)));
            await db.Set<WeightEntry>().IgnoreQueryFilters().Where(x => x.ClientId == setup.ClientId).ExecuteUpdateAsync(x => x
                .SetProperty(entry => entry.Date, Today.AddDays(-7)).SetProperty(entry => entry.CreatedAt, DateTimeOffset.UtcNow.AddDays(-7)));
            await db.Set<Client>().IgnoreQueryFilters().Where(x => x.Id == setup.ClientId)
                .ExecuteUpdateAsync(x => x.SetProperty(client => client.CheckInDueOn, Today));
        }
        var draft = await ReadAsync<FormVersionResponse>(await setup.Coach.PostAsync($"{formPath}/drafts", null));
        var comment = draft.Questions.Single(x => x.Text == "Comments");
        await ReadAsync<QuestionResponse>(await setup.Coach.PutAsJsonAsync($"{formPath}/questions/{comment.Id}",
            new QuestionInput(null, "How was the week?", QuestionType.LongText, false, 0, [])));
        await ReadAsync<QuestionResponse>(await setup.Coach.PostAsJsonAsync($"{formPath}/questions", new QuestionInput(null, "New question", QuestionType.ShortText, false, 9, [])));
        var version = await ReadAsync<FormVersionResponse>(await setup.Coach.PostAsync($"{formPath}/publish", null));
        Guid Question(string text) => version.Questions.Single(x => x.Text == text).Id;
        (await portal.PostAsJsonAsync($"/api/v1/me/forms/{setup.Form.DefinitionId}/submissions", new MyFormSubmissionInput(
        [
            new(Question("Current weight (kg)"), JsonSerializer.SerializeToElement(81.2m), null),
            new(Question("Energy (1–10)"), JsonSerializer.SerializeToElement(8), null),
            new(Question("How was the week?"), JsonSerializer.SerializeToElement("Better"), null),
            new(Question("New question"), JsonSerializer.SerializeToElement("New"), null),
        ], Today))).EnsureSuccessStatusCode();
        var second = (await portal.GetFromJsonAsync<MyCheckInsResponse>("/api/v1/me/check-ins"))!.History[0];

        context = await ContextAsync(second.Id);
        Assert.Equal((first.Id, Today.AddDays(-7)), (context.PreviousCheckInId!.Value, context.PreviousCheckInOn!.Value));
        Assert.Equal(-0.8m, context.Weight.ChangeSincePrevious);
        Assert.Equal([new SeriesPoint(Today.AddDays(-7), 82m), new SeriesPoint(Today, 81.2m)], context.Weight.Points);
        Assert.Equal((Today.AddDays(-6), Today), (context.Adherence!.From, context.Adherence.To));
        var current = (await setup.Coach.GetFromJsonAsync<CheckInDetail>($"/api/v1/check-ins/{second.Id}"))!.Answers;
        Assert.Equal(["Current weight (kg)", "How was the week?", "Energy (1–10)", "New question"], current.Select(x => x.QuestionText));
        string? Before(string text) => context.PreviousAnswers.SingleOrDefault(x => x.QuestionStableKey == current.Single(a => a.QuestionText == text).QuestionStableKey)?.ValueJson;
        Assert.Equal(("\"Tired\"", "7", null), (Before("How was the week?"), Before("Energy (1–10)"), Before("New question")));

        // The older check-in still shows what it showed then, and nobody else reads it.
        Assert.Equal([82m], (await ContextAsync(first.Id)).Weight.Points.Select(x => x.Value));
        Assert.Equal(HttpStatusCode.NotFound, (await setup.OtherCoach.GetAsync($"/api/v1/check-ins/{second.Id}/context")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await portal.GetAsync($"/api/v1/check-ins/{second.Id}/context")).StatusCode);

        async Task<CheckInContextResponse> ContextAsync(Guid id) => await ReadAsync<CheckInContextResponse>(await setup.Coach.GetAsync($"/api/v1/check-ins/{id}/context"));
    }

    [Fact]
    public async Task Overdue_check_ins_adherence_isolation_and_transfer()
    {
        var setup = await SetUpAsync();
        var portal = setup.Portal;
        // Weekly, due yesterday's weekday, from two weeks ago: due 8 days ago and yesterday; the next due date is in 6 days.
        await ReadAsync<CheckInScheduleResponse>(await setup.Coach.PutAsJsonAsync(SchedulePath(setup),
            new CheckInScheduleInput(setup.Form.DefinitionId, 1, Today.AddDays(-1).DayOfWeek, Today.AddDays(-14))));
        // Time passes: the client joined two weeks ago and missed the check-in due two days ago.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoachHubDbContext>();
            await db.Set<Client>().IgnoreQueryFilters().Where(x => x.Id == setup.ClientId)
                .ExecuteUpdateAsync(x => x.SetProperty(client => client.CheckInDueOn, Today.AddDays(-2)).SetProperty(client => client.JoinDate, Today.AddDays(-13)));
        }
        Assert.Equal(ClientStatus.CheckInOverdue, (await ClientAsync(setup)).Status);
        var overdue = (await setup.Coach.GetFromJsonAsync<PagedResult<CheckInDueResponse>>("/api/v1/check-ins/due?state=Overdue&pageSize=100"))!;
        Assert.Equal(2, Assert.Single(overdue.Items, x => x.ClientId == setup.ClientId).DaysOverdue);
        Assert.Contains((await setup.Coach.GetFromJsonAsync<PagedResult<ClientResponse>>("/api/v1/clients?status=CheckInOverdue&pageSize=100"))!.Items,
            x => x.Id == setup.ClientId);

        // A late check-in counts for the latest due date that passed (yesterday), marked late.
        (await portal.PostAsJsonAsync($"/api/v1/me/forms/{setup.Form.DefinitionId}/submissions", Answers(setup, 80m, null))).EnsureSuccessStatusCode();
        var checkIn = Assert.Single((await portal.GetFromJsonAsync<MyCheckInsResponse>("/api/v1/me/check-ins"))!.History);
        Assert.Equal((Today.AddDays(-1), true), (checkIn.DueOn, checkIn.IsLate));
        Assert.Equal(ClientStatus.NeedsReview, (await ClientAsync(setup)).Status);

        // Adherence (§30): one of two check-ins due; steps met on 1 of 14 days; weights 15 and 5.
        await setup.Coach.PutAsJsonAsync($"/api/v1/clients/{setup.ClientId}/progress/targets", new LifestyleTargetValues(10000, null, null));
        (await portal.PutAsJsonAsync($"/api/v1/me/progress/steps/{Today:yyyy-MM-dd}", new StepsInput(12000))).EnsureSuccessStatusCode();
        var range = $"from={Today.AddDays(-13):yyyy-MM-dd}&to={Today:yyyy-MM-dd}";
        var adherence = (await setup.Coach.GetFromJsonAsync<AdherenceResponse>($"/api/v1/clients/{setup.ClientId}/progress/adherence?{range}"))!;
        Assert.Equal(50m, adherence.Areas.Single(x => x.Area == AdherenceArea.CheckIn).Percent);
        Assert.Equal(7.1m, adherence.Areas.Single(x => x.Area == AdherenceArea.Steps).Percent);
        Assert.Null(adherence.Areas.Single(x => x.Area == AdherenceArea.Water).Percent);
        Assert.Equal(39.3m, adherence.OverallPercent);
        Assert.Equal(adherence.OverallPercent, (await portal.GetFromJsonAsync<AdherenceResponse>($"/api/v1/me/progress/adherence?{range}"))!.OverallPercent);
        var dashboard = (await setup.Coach.GetFromJsonAsync<ProgressDashboardResponse>($"/api/v1/clients/{setup.ClientId}/progress/dashboard?{range}"))!;
        Assert.Equal((1, 2, 1), (dashboard.CheckIn.Adherence.Completed, dashboard.CheckIn.Adherence.Due, dashboard.CheckIn.Adherence.Late));

        // Days before the client joined are not missed days: with a start three days ago, steps were met on 1 of 4.
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<CoachHubDbContext>().Set<Client>().IgnoreQueryFilters().Where(x => x.Id == setup.ClientId)
                .ExecuteUpdateAsync(x => x.SetProperty(client => client.JoinDate, Today.AddDays(-3)));
        adherence = (await setup.Coach.GetFromJsonAsync<AdherenceResponse>($"/api/v1/clients/{setup.ClientId}/progress/adherence?{range}"))!;
        Assert.Equal(25m, adherence.Areas.Single(x => x.Area == AdherenceArea.Steps).Percent);

        // Isolation: another coach finds nothing; a sibling client neither; roles stay in their lanes.
        Assert.Equal(HttpStatusCode.NotFound, (await setup.OtherCoach.GetAsync($"/api/v1/check-ins/{checkIn.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await setup.OtherCoach.PostAsJsonAsync($"/api/v1/check-ins/{checkIn.Id}/approve", new CheckInReviewInput(null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await setup.OtherCoach.GetAsync(SchedulePath(setup))).StatusCode);
        Assert.DoesNotContain((await setup.OtherCoach.GetFromJsonAsync<PagedResult<CheckInSummary>>("/api/v1/check-ins?pageSize=100"))!.Items, x => x.Id == checkIn.Id);
        var sibling = await ReadAsync<ClientResponse>(await setup.Coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Sibling " + setup.Tag, null, null, null)));
        var siblingPortal = factory.CreateClientAreaClient(setup.CoachId, sibling.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await siblingPortal.GetAsync($"/api/v1/me/check-ins/{checkIn.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await portal.GetAsync("/api/v1/check-ins")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await setup.Coach.GetAsync("/api/v1/me/check-ins")).StatusCode);

        // Transfer (D7): the check-ins follow the client; the schedule (the old coach's form) ends.
        using var admin = factory.CreateAdminClient();
        (await admin.PostAsJsonAsync($"/api/v1/clients/{setup.ClientId}/transfer", new ClientTransferInput(setup.OtherCoachId))).EnsureSuccessStatusCode();
        Assert.Equal(checkIn.Id, (await setup.OtherCoach.GetFromJsonAsync<CheckInDetail>($"/api/v1/check-ins/{checkIn.Id}"))!.CheckIn.Id);
        Assert.Equal(HttpStatusCode.NoContent, (await setup.OtherCoach.GetAsync(SchedulePath(setup))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await setup.Coach.GetAsync($"/api/v1/check-ins/{checkIn.Id}")).StatusCode);

        // Deleting the client removes its check-ins with their submissions.
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/clients/{setup.ClientId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/v1/check-ins/{checkIn.Id}")).StatusCode);
    }

    [Fact]
    public async Task Adherence_counts_each_past_day_under_the_schedule_then_in_force()
    {
        var setup = await SetUpAsync();
        // Weekly, due yesterday's weekday, from two weeks ago: due 8 days ago and yesterday, both missed.
        await ReadAsync<CheckInScheduleResponse>(await setup.Coach.PutAsJsonAsync(SchedulePath(setup),
            new CheckInScheduleInput(setup.Form.DefinitionId, 1, Today.AddDays(-1).DayOfWeek, Today.AddDays(-14))));
        var range = $"from={Today.AddDays(-13):yyyy-MM-dd}&to={Today:yyyy-MM-dd}";
        async Task<(int Completed, int Due)> CheckInAdherenceAsync()
        {
            var dashboard = (await setup.Coach.GetFromJsonAsync<ProgressDashboardResponse>($"/api/v1/clients/{setup.ClientId}/progress/dashboard?{range}"))!;
            return (dashboard.CheckIn.Adherence.Completed, dashboard.CheckIn.Adherence.Due);
        }
        Assert.Equal((0, 2), await CheckInAdherenceAsync());

        // P22: the coach moves to every 4 weeks with no due date in the range. The past two weeks keep the weekly terms.
        await ReadAsync<CheckInScheduleResponse>(await setup.Coach.PutAsJsonAsync(SchedulePath(setup),
            new CheckInScheduleInput(setup.Form.DefinitionId, 4, Today.AddDays(-3).DayOfWeek, Today.AddDays(-28))));
        Assert.Equal((0, 2), await CheckInAdherenceAsync());

        // Stopping and setting it again with a past start does not count those days twice.
        Assert.Equal(HttpStatusCode.NoContent, (await setup.Coach.DeleteAsync(SchedulePath(setup))).StatusCode);
        Assert.Equal((0, 2), await CheckInAdherenceAsync());
        await ReadAsync<CheckInScheduleResponse>(await setup.Coach.PutAsJsonAsync(SchedulePath(setup),
            new CheckInScheduleInput(setup.Form.DefinitionId, 1, Today.AddDays(-1).DayOfWeek, Today.AddDays(-14))));
        Assert.Equal((0, 2), await CheckInAdherenceAsync());

        // The history follows the client to the new coach.
        using var admin = factory.CreateAdminClient();
        (await admin.PostAsJsonAsync($"/api/v1/clients/{setup.ClientId}/transfer", new ClientTransferInput(setup.OtherCoachId))).EnsureSuccessStatusCode();
        var moved = (await setup.OtherCoach.GetFromJsonAsync<ProgressDashboardResponse>($"/api/v1/clients/{setup.ClientId}/progress/dashboard?{range}"))!;
        Assert.Equal((0, 2), (moved.CheckIn.Adherence.Completed, moved.CheckIn.Adherence.Due));
    }

    [Fact]
    public async Task Coaches_search_check_ins_by_client_form_and_dates()
    {
        var setup = await SetUpAsync();
        await ReadAsync<CheckInScheduleResponse>(await setup.Coach.PutAsJsonAsync(SchedulePath(setup),
            new CheckInScheduleInput(setup.Form.DefinitionId, 1, Today.AddDays(2).DayOfWeek, Today)));
        (await setup.Portal.PostAsJsonAsync($"/api/v1/me/forms/{setup.Form.DefinitionId}/submissions", Answers(setup, 81m, null))).EnsureSuccessStatusCode();
        var checkIn = Assert.Single((await setup.Portal.GetFromJsonAsync<MyCheckInsResponse>("/api/v1/me/check-ins"))!.History);

        async Task<IReadOnlyList<Guid>> FindAsync(HttpClient http, string filters) =>
            (await http.GetFromJsonAsync<PagedResult<CheckInSummary>>($"/api/v1/check-ins?pageSize=100&{filters}"))!.Items.Select(x => x.Id).ToArray();

        // §50: the client's name (any case), the form, the due date and the day it was sent; ranges include both ends.
        Assert.Contains(checkIn.Id, await FindAsync(setup.Coach, $"searchTerm=CHECKER%20{setup.Tag}"));
        Assert.Empty(await FindAsync(setup.Coach, $"searchTerm=nobody-{setup.Tag}"));
        Assert.Contains(checkIn.Id, await FindAsync(setup.Coach, $"formDefinitionId={setup.Form.DefinitionId}"));
        Assert.DoesNotContain(checkIn.Id, await FindAsync(setup.Coach, $"formDefinitionId={setup.InitialForm.DefinitionId}"));
        Assert.Contains(checkIn.Id, await FindAsync(setup.Coach, $"dueFrom={Today.AddDays(2):yyyy-MM-dd}&dueTo={Today.AddDays(2):yyyy-MM-dd}"));
        Assert.DoesNotContain(checkIn.Id, await FindAsync(setup.Coach, $"dueFrom={Today.AddDays(3):yyyy-MM-dd}"));
        Assert.Contains(checkIn.Id, await FindAsync(setup.Coach, $"submittedFrom={Today:yyyy-MM-dd}&submittedTo={Today:yyyy-MM-dd}&status=AwaitingReview"));
        Assert.DoesNotContain(checkIn.Id, await FindAsync(setup.Coach, $"submittedTo={Today.AddDays(-1):yyyy-MM-dd}"));
        Assert.DoesNotContain(checkIn.Id, await FindAsync(setup.Coach, "status=Approved"));
        Assert.Equal(HttpStatusCode.BadRequest,
            (await setup.Coach.GetAsync($"/api/v1/check-ins?dueFrom={Today:yyyy-MM-dd}&dueTo={Today.AddDays(-1):yyyy-MM-dd}")).StatusCode);

        // The scheduled clients list searches by name too.
        var due = (await setup.Coach.GetFromJsonAsync<PagedResult<CheckInDueResponse>>($"/api/v1/check-ins/due?searchTerm=checker%20{setup.Tag}"))!;
        Assert.Equal(setup.ClientId, Assert.Single(due.Items).ClientId);

        // Another coach's search never reaches this coach's clients.
        Assert.Empty(await FindAsync(setup.OtherCoach, $"searchTerm=Checker%20{setup.Tag}"));
        Assert.Empty((await setup.OtherCoach.GetFromJsonAsync<PagedResult<CheckInDueResponse>>($"/api/v1/check-ins/due?searchTerm=Checker%20{setup.Tag}"))!.Items);
    }

    [Fact]
    public async Task Choices_read_as_the_client_saw_them_and_a_refused_measure_is_explained_at_its_question()
    {
        var setup = await SetUpAsync();
        var formPath = $"/api/v1/assessment-forms/{setup.Form.DefinitionId}";
        await ReadAsync<FormVersionResponse>(await setup.Coach.PostAsync($"{formPath}/drafts", null));
        async Task<Guid> ChoiceAsync(string text, QuestionType type, int order, params OptionInput[] options) =>
            (await ReadAsync<QuestionResponse>(await setup.Coach.PostAsJsonAsync($"{formPath}/questions", new QuestionInput(null, text, type, false, order, options)))).Id;
        var stress = await ChoiceAsync("Stress", QuestionType.SingleChoice, 5, new OptionInput("Low", "High", 0), new OptionInput("2", "Calm", 1));
        var meals = await ChoiceAsync("Meals skipped", QuestionType.MultipleChoice, 6, new OptionInput("a", "Breakfast", 0), new OptionInput("b", "Dinner", 1));
        var published = await ReadAsync<FormVersionResponse>(await setup.Coach.PostAsync($"{formPath}/publish", null));
        (await setup.Coach.PutAsJsonAsync(SchedulePath(setup), new CheckInScheduleInput(setup.Form.DefinitionId, 1, Today.DayOfWeek, Today))).EnsureSuccessStatusCode();
        var weight = published.Questions.Single(x => x.Metric == QuestionMetric.WeightKg).Id;
        var energy = published.Questions.Single(x => x.Text.StartsWith("Energy", StringComparison.Ordinal)).Id;
        Task<HttpResponseMessage> SendAsync(decimal kg) => setup.Portal.PostAsJsonAsync($"/api/v1/me/forms/{setup.Form.DefinitionId}/submissions", new MyFormSubmissionInput([
            new(weight, JsonSerializer.SerializeToElement(kg), null), new(energy, JsonSerializer.SerializeToElement(7), null),
            new(stress, JsonSerializer.SerializeToElement("Low"), null), new(meals, JsonSerializer.SerializeToElement(new[] { "b", "a" }), null)], Today));

        // The refusal names no parameter, sits at its question, and has its translation.
        var refused = await SendAsync(900);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync()).RootElement;
        Assert.DoesNotContain("Parameter", problem.GetProperty("errors").GetProperty(weight.ToString())[0].GetString());
        Assert.NotNull(problem.GetProperty("errorCodes").GetProperty(weight.ToString())[0].GetString());

        (await SendAsync(82)).EnsureSuccessStatusCode();
        var checkIn = Assert.Single((await setup.Portal.GetFromJsonAsync<MyCheckInsResponse>("/api/v1/me/check-ins"))!.History);
        var answers = (await setup.Coach.GetFromJsonAsync<CheckInDetail>($"/api/v1/check-ins/{checkIn.Id}"))!.Answers;
        Assert.Equal(["High"], answers.Single(x => x.QuestionText == "Stress").ChoiceLabels!);
        Assert.Equal(["Dinner", "Breakfast"], answers.Single(x => x.QuestionText == "Meals skipped").ChoiceLabels!);
        Assert.Null(answers.Single(x => x.QuestionText == "Current weight (kg)").ChoiceLabels);

        using var scope = factory.Services.CreateScope();
        var exported = Assert.Single(await scope.ServiceProvider.GetRequiredService<IExportRepository>().CheckInsAsync(setup.ClientId, default));
        Assert.Equal(2, exported.Options.Select(x => x.FormQuestionId).Distinct().Count());
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    private static string SchedulePath(Setup setup) => $"/api/v1/clients/{setup.ClientId}/check-in-schedule";

    private async Task<ClientResponse> ClientAsync(Setup setup) =>
        (await setup.Coach.GetFromJsonAsync<ClientDetailResponse>($"/api/v1/clients/{setup.ClientId}"))!.Client;

    private static MyFormSubmissionInput Answers(Setup setup, decimal weight, Guid? photo, string? comment = null)
    {
        var answers = new List<AnswerInput>
        {
            new(setup.WeightQuestion, JsonSerializer.SerializeToElement(weight), null),
            new(setup.EnergyQuestion, JsonSerializer.SerializeToElement(7), null),
        };
        if (photo is { } media) answers.Add(new(setup.PhotoQuestion, JsonSerializer.SerializeToElement<object?>(null), media));
        if (comment is not null) answers.Add(new(setup.CommentQuestion, JsonSerializer.SerializeToElement(comment), null));
        return new MyFormSubmissionInput(answers, Today);
    }

    private static async Task<MediaMetadata> UploadAsync(HttpClient portal)
    {
        var file = new ByteArrayContent(MeEndpointTests.Png);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        return await ReadAsync<MediaMetadata>(await portal.PostAsync("/api/v1/me/forms/media", new MultipartFormDataContent { { file, "file", "front.png" } }));
    }

    private sealed record Setup(
        Guid CoachId, HttpClient Coach, Guid OtherCoachId, HttpClient OtherCoach, Guid ClientId, HttpClient Portal,
        FormVersionResponse Form, FormVersionResponse InitialForm, Guid WeightQuestion, Guid EnergyQuestion, Guid PhotoQuestion,
        Guid CommentQuestion, string Tag);

    /// <summary>A coach's published weekly check-in: weight (bound), energy, a front photo (bound) and comments.</summary>
    private async Task<Setup> SetUpAsync()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var coachId = await factory.CreateCoachAsync();
        var coach = (await factory.CreateSignedInAccountAsync(AuthRoles.Coach, coachId)).Http;
        var otherCoachId = await factory.CreateCoachAsync();
        var client = await ReadAsync<ClientResponse>(await coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput("Checker " + tag, null, null, null)));
        var portal = (await factory.CreateSignedInAccountAsync(AuthRoles.Client, coachId, client.Id)).Http;

        async Task<FormVersionResponse> FormAsync(string name, AssessmentFormType type) =>
            await ReadAsync<FormVersionResponse>(await coach.PostAsJsonAsync("/api/v1/assessment-forms", new CreateFormInput(name, type)));
        async Task<Guid> QuestionAsync(Guid form, string text, QuestionType type, bool required, int order, QuestionMetric? metric = null) =>
            (await ReadAsync<QuestionResponse>(await coach.PostAsJsonAsync($"/api/v1/assessment-forms/{form}/questions",
                new QuestionInput(null, text, type, required, order, [], metric)))).Id;
        var checkIn = await FormAsync("Weekly check-in " + tag, AssessmentFormType.CheckIn);
        // A measure needs the matching answer type.
        Assert.Equal(HttpStatusCode.BadRequest, (await coach.PostAsJsonAsync($"/api/v1/assessment-forms/{checkIn.DefinitionId}/questions",
            new QuestionInput(null, "Weight", QuestionType.ShortText, true, 0, [], QuestionMetric.WeightKg))).StatusCode);
        var weight = await QuestionAsync(checkIn.DefinitionId, "Current weight (kg)", QuestionType.Number, true, 0, QuestionMetric.WeightKg);
        var energy = await QuestionAsync(checkIn.DefinitionId, "Energy (1–10)", QuestionType.Number, true, 1);
        var photo = await QuestionAsync(checkIn.DefinitionId, "Front photo", QuestionType.MediaUpload, false, 2, QuestionMetric.FrontPhoto);
        var comment = await QuestionAsync(checkIn.DefinitionId, "Comments", QuestionType.LongText, false, 3);
        var published = await ReadAsync<FormVersionResponse>(await coach.PostAsync($"/api/v1/assessment-forms/{checkIn.DefinitionId}/publish", null));
        var initial = await FormAsync("Initial " + tag, AssessmentFormType.InitialAssessment);
        await QuestionAsync(initial.DefinitionId, "Goal", QuestionType.ShortText, true, 0);
        await ReadAsync<FormVersionResponse>(await coach.PostAsync($"/api/v1/assessment-forms/{initial.DefinitionId}/publish", null));
        return new Setup(coachId, coach, otherCoachId, factory.CreateCoachClient(otherCoachId), client.Id, portal,
            published, initial, weight, energy, photo, comment, tag);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
