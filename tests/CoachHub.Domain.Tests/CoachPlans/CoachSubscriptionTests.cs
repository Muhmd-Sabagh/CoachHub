using CoachHub.Domain.CoachPlans;

namespace CoachHub.Domain.Tests.CoachPlans;

/// <summary>What coaches pay the platform for (P26): statuses, the days of grace, payments and voiding.</summary>
public sealed class CoachSubscriptionTests
{
    private static readonly DateOnly Today = new(2027, 1, 10);
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Currency = Guid.NewGuid();
    private static readonly PlatformPlan Plan = PlatformPlan.Create("Basic", "أساسية", new PlanTerms(500m, Currency, 1, 30, 5m), true);

    [Theory]
    [InlineData(1, CoachPlanStatus.Active)]
    [InlineData(0, CoachPlanStatus.PastDue)] // The end date is the first day without the plan.
    [InlineData(-6, CoachPlanStatus.PastDue)] // The last day of grace.
    [InlineData(-7, CoachPlanStatus.Ended)]
    public void The_plan_runs_out_through_seven_days_of_grace(int endsIn, CoachPlanStatus expected)
    {
        var endsOn = Today.AddDays(endsIn);

        Assert.Equal(expected, CoachSubscription.StatusOn(Today, true, endsOn, isTrial: false));
        Assert.Equal(expected == CoachPlanStatus.Active ? CoachPlanStatus.Trial : expected, CoachSubscription.StatusOn(Today, true, endsOn, isTrial: true));
        Assert.Equal(expected != CoachPlanStatus.Ended, CoachSubscription.CanWrite(expected));
    }

    [Fact]
    public void A_switched_off_coach_is_suspended_whatever_the_plan_says_and_no_plan_means_no_limits()
    {
        Assert.Equal(CoachPlanStatus.Suspended, CoachSubscription.StatusOn(Today, false, Today.AddYears(1), false));
        Assert.False(CoachSubscription.CanWrite(CoachPlanStatus.Suspended));
        Assert.Equal(CoachPlanStatus.None, CoachSubscription.StatusOn(Today, true, null, false));
        Assert.True(CoachSubscription.CanWrite(CoachPlanStatus.None));
    }

    [Fact]
    public void A_payment_follows_the_current_period_and_turns_a_trial_into_a_paid_plan()
    {
        var subscription = Started(trialDays: 14);
        Assert.True(subscription.IsTrial);

        var payment = subscription.Pay(500m, Today, 1, " TR-1 ", Today, Now);

        Assert.Equal((Today.AddDays(14), Today.AddDays(14).AddMonths(1)), (payment.PeriodStart, payment.PeriodEnd));
        Assert.Equal((Today.AddDays(14).AddMonths(1), false, "TR-1"), (subscription.EndsOn, subscription.IsTrial, payment.Reference));
    }

    [Fact]
    public void Paying_in_grace_continues_the_period_and_paying_after_it_starts_today()
    {
        var late = Started(trialDays: 0);
        var lastGraceDay = Today.AddDays(6);
        Assert.Equal(Today.AddMonths(1), late.Pay(500m, lastGraceDay, 1, null, lastGraceDay, Now).PeriodEnd);

        var ended = Started(trialDays: 0);
        var readOnlyDay = Today.AddDays(7);
        Assert.Equal(ended.ReadOnlyFrom, readOnlyDay);
        Assert.Equal(readOnlyDay.AddMonths(1), ended.Pay(500m, readOnlyDay, 1, null, readOnlyDay, Now).PeriodEnd);
    }

    [Fact]
    public void Zero_months_only_records_the_money()
    {
        var subscription = Started(trialDays: 14);

        var payment = subscription.Pay(50m, Today, 0, null, Today, Now);

        Assert.Null(payment.PeriodEnd);
        Assert.Equal((Today.AddDays(14), true), (subscription.EndsOn, subscription.IsTrial));
    }

    [Fact]
    public void Voiding_the_latest_payment_restores_the_end_date_and_an_older_one_leaves_it()
    {
        var subscription = Started(trialDays: 14);
        var first = subscription.Pay(500m, Today, 1, null, Today, Now);
        var second = subscription.Pay(500m, Today, 1, null, Today, Now);
        var afterTwo = subscription.EndsOn;

        subscription.Void(first, "Wrong coach", Now);
        Assert.Equal(afterTwo, subscription.EndsOn);

        subscription.Void(second, "Wrong coach", Now);
        Assert.Equal(first.PeriodEnd, subscription.EndsOn);
        Assert.Throws<InvalidOperationException>(() => subscription.Void(second, "Again", Now));
    }

    [Fact]
    public void Voiding_the_payment_that_ended_a_trial_brings_the_trial_back()
    {
        var subscription = Started(trialDays: 14);
        subscription.Void(subscription.Pay(500m, Today, 1, null, Today, Now), "Typed twice", Now);

        Assert.Equal((Today.AddDays(14), true), (subscription.EndsOn, subscription.IsTrial));
    }

    [Fact]
    public void Changing_a_plan_never_changes_what_was_sold()
    {
        var plan = PlatformPlan.Create("Pro", null, new PlanTerms(900m, Currency, 1, 100, null), true);
        var subscription = CoachSubscription.Start(Guid.NewGuid(), plan, 0, Today);

        plan.Update("Pro 2027", null, new PlanTerms(1200m, Currency, 3, 80, 10m), true);

        Assert.Equal(("Pro", 900m, 1, 100, (decimal?)null),
            (subscription.PlanNameEn, subscription.Price, subscription.BillingMonths, subscription.MaxActiveClients, subscription.StorageGigabytes));
    }

    [Fact]
    public void Wrong_amounts_dates_and_terms_are_refused()
    {
        var subscription = Started(trialDays: 0);

        Assert.ThrowsAny<ArgumentException>(() => subscription.Pay(1.234m, Today, 1, null, Today, Now));
        Assert.ThrowsAny<ArgumentException>(() => subscription.Pay(500m, Today.AddDays(1), 1, null, Today, Now));
        Assert.ThrowsAny<ArgumentException>(() => subscription.Pay(500m, Today, -1, null, Today, Now));
        Assert.ThrowsAny<ArgumentException>(() => subscription.Change(Plan, Plan.Terms, false, Today.AddDays(-1)));
        Assert.ThrowsAny<ArgumentException>(() => subscription.Change(Plan, Plan.Terms with { MaxActiveClients = 0 }, false, Today));
        Assert.Throws<ArgumentException>(() => subscription.Void(Started(0).Pay(1m, Today, 0, null, Today, Now), "Other coach", Now));
        Assert.Throws<ArgumentException>(() => CoachSubscription.Start(Guid.NewGuid(), Plan, 366, Today));
    }

    private static CoachSubscription Started(int trialDays) => CoachSubscription.Start(Guid.NewGuid(), Plan, trialDays, Today);
}
