using CoachHub.Domain.Automations;
using CoachHub.Domain.Clients;

namespace CoachHub.Domain.Tests.Automations;

public sealed class AutomationTests
{
    private static readonly Guid Coach = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 22, 30, 0, TimeSpan.Zero);
    private static readonly AutomationAction Hello = new(AutomationStepKind.SendMessage, " Hello {name} ");

    private static Automation Of(int offset, params (int Day, AutomationAction Action)[] steps)
    {
        var automation = Automation.Create(Coach);
        automation.Set(" Onboarding ", true, true, new TimeOnly(9, 0, 30), offset, steps, Now);
        return automation;
    }

    private static AutomationRun RunOf(Automation automation) =>
        AutomationRun.For(automation, Client.Create(automation.CoachId, "Mona", null, null, new DateOnly(2026, 1, 1)), Now);

    [Fact]
    public void Day_one_is_the_day_where_the_coach_is_and_steps_run_at_their_time()
    {
        // 22:30 UTC on New Year's Eve is already 1 January in Cairo.
        var run = RunOf(Of(120, (8, Hello), (1, Hello)));
        Assert.Equal(AutomationRunStatus.Waiting, run.Status);
        Assert.All(run.Steps, x => Assert.Null(x.DueAt));

        run.Start(Now);

        Assert.Equal(new DateOnly(2027, 1, 1), run.StartedOn);
        var steps = run.Steps.OrderBy(x => x.Order).ToArray();
        Assert.Equal([1, 8], steps.Select(x => x.Day));
        Assert.Equal(new DateTimeOffset(2027, 1, 1, 7, 0, 0, TimeSpan.Zero), steps[0].DueAt);
        Assert.Equal(new DateOnly(2027, 1, 8), run.DayOf(steps[1]));
        Assert.Throws<InvalidOperationException>(() => run.Start(Now));
    }

    [Fact]
    public void A_run_ends_with_its_last_step_and_a_failed_step_can_be_tried_again()
    {
        var run = RunOf(Of(0, (1, Hello), (2, Hello)));
        run.Start(Now);
        var steps = run.Steps.OrderBy(x => x.Order).ToArray();
        run.Fail(steps[0].Id, AutomationProblem.Unexpected, Now);
        Assert.Equal(AutomationRunStatus.Running, run.Status);
        Assert.Throws<InvalidOperationException>(() => run.Complete(steps[0].Id, Now));
        run.Skip(steps[1].Id, null, Now);
        Assert.Equal(AutomationRunStatus.Finished, run.Status);

        run.Retry(steps[0].Id, Now.AddDays(30));
        Assert.Equal((AutomationRunStatus.Running, Now.AddDays(30)), (run.Status, steps[0].DueAt!.Value));
        Assert.Throws<InvalidOperationException>(() => run.Retry(steps[1].Id, Now));
        run.Stop(Now);
        Assert.Equal(AutomationRunStatus.Stopped, run.Status);
        Assert.Throws<InvalidOperationException>(() => run.Complete(steps[0].Id, Now));
        Assert.Throws<InvalidOperationException>(() => run.Stop(Now));
    }

    [Fact]
    public void A_run_keeps_the_steps_it_started_with()
    {
        var automation = Of(0, (1, Hello));
        var run = RunOf(automation);
        automation.Set("Other", false, false, new TimeOnly(10, 0), 60, [(5, Hello with { Text = "Later" })], Now);
        Assert.Equal(("Onboarding", "Hello {name}"), (run.Name, Assert.Single(run.Steps).Text));
        Assert.Throws<ArgumentException>(() => AutomationRun.For(automation, Client.Create(Guid.NewGuid(), "Omar", null, null, new DateOnly(2026, 1, 1)), Now));
    }

    [Fact]
    public void Steps_keep_only_the_fields_of_their_kind_and_need_all_of_them()
    {
        var plan = Guid.NewGuid();
        Assert.Equal(new AutomationAction(AutomationStepKind.GiveDietPlan, PlanId: plan),
            new AutomationAction(AutomationStepKind.GiveDietPlan, "ignored", plan, Guid.NewGuid(), 1, DayOfWeek.Monday).Validated());
        AutomationAction[] incomplete =
        [
            new(AutomationStepKind.SendMessage, " "), new(AutomationStepKind.SendMessage, new string('x', AutomationAction.MaximumTextLength + 1)),
            new(AutomationStepKind.AskForm), new(AutomationStepKind.GiveDietPlan), new(AutomationStepKind.GiveWorkoutPlan, PlanId: Guid.Empty),
            new(AutomationStepKind.StartCheckIns, FormDefinitionId: plan, IntervalWeeks: 3, DueWeekday: DayOfWeek.Monday),
            new(AutomationStepKind.StartCheckIns, FormDefinitionId: plan, IntervalWeeks: 1), new((AutomationStepKind)99)
        ];
        Assert.All(incomplete, action => Assert.Equal("steps", Assert.Throws<ArgumentException>(() => action.Validated()).ParamName));
        Assert.Throws<ArgumentException>(() => Of(0));
        Assert.Throws<ArgumentException>(() => Of(0, (0, Hello)));
        Assert.Throws<ArgumentException>(() => Of(0, (Automation.MaximumDay + 1, Hello)));
        Assert.Throws<ArgumentException>(() => Of(0, Enumerable.Repeat((1, Hello), Automation.MaximumSteps + 1).ToArray()));
    }
}
