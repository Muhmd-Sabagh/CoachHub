using CoachHub.Domain.Billing;
using CoachHub.Domain.Clients;
using CoachHub.Domain.Settings;

namespace CoachHub.Domain.Tests.Clients;

public sealed class SubscriptionAccessTests
{
    private static readonly Guid Coach = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 10, 22);
    private static readonly DateTimeOffset Now = new(2026, 10, 22, 9, 0, 0, TimeSpan.Zero);

    private static Subscription Sub(Guid clientId, DateOnly start, int months = 1) =>
        Subscription.Create(Coach, clientId, Guid.NewGuid(), start, months, 100, Guid.NewGuid(), null, 0);

    [Fact]
    public void A_subscription_is_pending_active_suspended_or_expired()
    {
        var client = Guid.NewGuid();
        Assert.Equal(SubscriptionStatus.Pending, Sub(client, Today.AddDays(1)).StatusOn(Today));
        var running = Sub(client, Today.AddDays(-5));
        Assert.Equal(SubscriptionStatus.Active, running.StatusOn(Today));
        Assert.Equal(SubscriptionStatus.Expired, running.StatusOn(running.EndDate));
        running.Suspend(" Payment late ", Today, Now);
        Assert.Equal((SubscriptionStatus.Suspended, "Payment late", false), (running.StatusOn(Today), running.SuspensionReason, running.IsActiveOn(Today)));
        // Suspension does not move the end date, and an ended subscription counts as expired.
        Assert.Equal(Today.AddDays(-5).AddMonths(1), running.EndDate);
        Assert.Equal(SubscriptionStatus.Expired, running.StatusOn(running.EndDate));
        running.Resume();
        Assert.Equal((SubscriptionStatus.Active, (DateTimeOffset?)null), (running.StatusOn(Today), running.SuspendedAt));
    }

    [Fact]
    public void Suspending_needs_a_reason_and_a_running_or_future_subscription()
    {
        var client = Guid.NewGuid();
        var running = Sub(client, Today.AddDays(-5));
        Assert.Equal("reason", Assert.Throws<ArgumentException>(() => running.Suspend(" ", Today, Now)).ParamName);
        running.Suspend("Paused", Today, Now);
        Assert.Throws<InvalidOperationException>(() => running.Suspend("Again", Today, Now));
        Assert.Throws<InvalidOperationException>(() => Sub(client, Today.AddMonths(-3)).Suspend("Late", Today, Now));
        Assert.Throws<InvalidOperationException>(() => Sub(client, Today).Resume());
        var future = Sub(client, Today.AddDays(10));
        future.Suspend("Holiday", Today, Now);
        Assert.Equal(SubscriptionStatus.Suspended, future.StatusOn(Today));
    }

    [Fact]
    public void A_client_takes_the_best_status_of_their_subscriptions()
    {
        var client = Client.Create(Coach, "Client", null, null, Today);
        Assert.Equal(SubscriptionStatus.Inactive, client.GetSubscriptionStatus(Today));
        client.AddSubscription(Sub(client.Id, Today.AddMonths(-3)));
        Assert.Equal(SubscriptionStatus.Expired, client.GetSubscriptionStatus(Today));
        client.AddSubscription(Sub(client.Id, Today.AddDays(3)));
        Assert.Equal(SubscriptionStatus.Pending, client.GetSubscriptionStatus(Today));
        var current = Sub(client.Id, Today.AddDays(-1));
        current.Suspend("Paused", Today, Now);
        client.AddSubscription(current);
        Assert.Equal(SubscriptionStatus.Suspended, client.GetSubscriptionStatus(Today));
        client.AddSubscription(Sub(client.Id, Today.AddDays(-2)));
        Assert.Equal(SubscriptionStatus.Active, client.GetSubscriptionStatus(Today));
    }

    [Theory]
    [InlineData(SubscriptionPaymentStatus.NoInvoice)]
    [InlineData(SubscriptionPaymentStatus.Unpaid, 100, 0, InvoiceStatus.Issued)]
    [InlineData(SubscriptionPaymentStatus.PartiallyPaid, 100, 40, InvoiceStatus.PartiallyPaid)]
    [InlineData(SubscriptionPaymentStatus.Paid, 100, 100, InvoiceStatus.Paid)]
    [InlineData(SubscriptionPaymentStatus.Refunded, 100, 0, InvoiceStatus.Refunded)]
    [InlineData(SubscriptionPaymentStatus.NoInvoice, 100, 0, InvoiceStatus.Voided)]
    public void Payment_status_comes_from_the_invoices(SubscriptionPaymentStatus expected, double total = 0, double paid = 0, InvoiceStatus status = InvoiceStatus.Issued)
    {
        Assert.Equal(expected, Payment(1, total == 0 ? [] : [Bill(0, (decimal)total, (decimal)paid, status)]).Status);
    }

    /// <summary>One period per month from <see cref="Now"/>: the original sale and its renewals.</summary>
    private static SubscriptionPaymentState Payment(int periods, params SubscriptionInvoice[] invoices) => SubscriptionPayments.State(
        Enumerable.Range(0, periods).Select(x => new SubscriptionPeriod(x, 100, x == 0 ? null : Now.AddMonths(x))), invoices);

    private static SubscriptionInvoice Bill(int? period, decimal total = 100, decimal paid = 100, InvoiceStatus status = InvoiceStatus.Paid, int issuedInMonth = 0) =>
        new(total, paid, status, period, Now.AddMonths(issuedInMonth).AddDays(1));

    [Fact]
    public void A_period_without_an_invoice_is_not_paid()
    {
        void Expect(SubscriptionPaymentStatus status, int[] unbilled, SubscriptionPaymentState actual)
        {
            Assert.Equal(status, actual.Status);
            Assert.Equal(unbilled, actual.UnbilledPeriods);
        }
        Expect(SubscriptionPaymentStatus.NoInvoice, [0, 1], Payment(2));
        Expect(SubscriptionPaymentStatus.PartiallyPaid, [1], Payment(2, Bill(0)));
        Expect(SubscriptionPaymentStatus.PartiallyPaid, [1, 2], Payment(3, Bill(0)));
        Expect(SubscriptionPaymentStatus.Unpaid, [0], Payment(2, Bill(1, paid: 0, status: InvoiceStatus.Issued)));
        Expect(SubscriptionPaymentStatus.PartiallyPaid, [], Payment(2, Bill(0), Bill(1, 50, 0, InvoiceStatus.Issued)));
        // A discounted invoice bills its period in full; a voided one frees it, a refunded one keeps it.
        Expect(SubscriptionPaymentStatus.Paid, [], Payment(2, Bill(0), Bill(1, 60, 60)));
        Expect(SubscriptionPaymentStatus.PartiallyPaid, [1], Payment(2, Bill(0), Bill(1, paid: 0, status: InvoiceStatus.Voided)));
        Expect(SubscriptionPaymentStatus.PartiallyPaid, [], Payment(2, Bill(0), Bill(1, paid: 0, status: InvoiceStatus.Refunded)));
        Expect(SubscriptionPaymentStatus.Unpaid, [1], Payment(2, Bill(0, paid: 0, status: InvoiceStatus.Refunded)));
        // A free period needs no invoice.
        Expect(SubscriptionPaymentStatus.Paid, [], SubscriptionPayments.State([new(0, 100, null), new(1, 0, Now)], [Bill(0)]));
    }

    [Fact]
    public void A_refunded_invoice_counts_until_its_period_is_billed_again()
    {
        SubscriptionInvoice Refunded(int? period, int issuedInMonth = 0) => Bill(period, paid: 0, status: InvoiceStatus.Refunded, issuedInMonth: issuedInMonth);
        void Expect(SubscriptionPaymentStatus status, int[] refunded, SubscriptionPaymentState actual)
        {
            Assert.Equal(status, actual.Status);
            Assert.Empty(actual.UnbilledPeriods);
            Assert.Equal(refunded, actual.RefundedPeriods);
        }
        Expect(SubscriptionPaymentStatus.Refunded, [0], Payment(1, Refunded(0)));
        Expect(SubscriptionPaymentStatus.Unpaid, [], Payment(1, Refunded(0), Bill(0, paid: 0, status: InvoiceStatus.Issued)));
        Expect(SubscriptionPaymentStatus.Paid, [], Payment(1, Refunded(0), Refunded(0), Bill(0)));
        Expect(SubscriptionPaymentStatus.PartiallyPaid, [1], Payment(2, Bill(0), Refunded(1)));
        Expect(SubscriptionPaymentStatus.Paid, [], Payment(2, Bill(0), Refunded(1), Bill(1)));
        // Voiding the second invoice brings the refund back.
        Expect(SubscriptionPaymentStatus.Refunded, [0], Payment(1, Refunded(0), Bill(0, paid: 0, status: InvoiceStatus.Voided)));
        // An older refund that names no period is replaced by a later invoice for a period it may have billed.
        Expect(SubscriptionPaymentStatus.Refunded, [0, 1], Payment(2, Refunded(null, 1)));
        Expect(SubscriptionPaymentStatus.Paid, [], Payment(1, Refunded(null), Bill(0, issuedInMonth: 1)));
    }

    [Fact]
    public void An_older_invoice_above_the_price_covers_what_was_paid_ahead()
    {
        // 200 for two periods of 100; the third is open.
        Assert.Equal(SubscriptionPaymentStatus.Paid, Payment(2, Bill(null, 200, 200)).Status);
        Assert.Equal([2], Payment(3, Bill(null, 200, 200)).UnbilledPeriods);
        Assert.Equal(SubscriptionPaymentStatus.Paid, Payment(2, Bill(null, 150, 150)).Status);
        // An invoice that names its period bills only that one.
        Assert.Equal([1], Payment(2, Bill(0, 200, 200)).UnbilledPeriods);
    }

    [Fact]
    public void Older_invoices_that_name_no_period_keep_their_payer_paid()
    {
        // Issued after the renewal: it may bill either period, so neither is reported.
        Assert.Equal(SubscriptionPaymentStatus.Paid, Payment(2, Bill(null, issuedInMonth: 1)).Status);
        // A renewal recorded later was not billed by it.
        Assert.Equal([2], Payment(3, Bill(null, issuedInMonth: 1)).UnbilledPeriods);
        // Two invoices before the renewal: the second may have billed it in advance.
        Assert.Equal(SubscriptionPaymentStatus.Paid, Payment(2, Bill(null), Bill(null)).Status);
    }

    [Fact]
    public void Access_rules_default_to_read_only_for_expired_and_suspended()
    {
        var settings = PlatformSettings.CreateDefault(Now);
        Assert.Equal(FeatureAccess.Full, settings.AccessFor(SubscriptionStatus.Active, ClientFeature.Chat));
        Assert.Equal(FeatureAccess.ReadOnly, settings.AccessFor(SubscriptionStatus.Expired, ClientFeature.Nutrition));
        Assert.Equal(FeatureAccess.ReadOnly, settings.AccessFor(SubscriptionStatus.Suspended, ClientFeature.Chat));
        // An expired client can still ask their coach about renewing.
        Assert.Equal(FeatureAccess.Full, settings.AccessFor(SubscriptionStatus.Expired, ClientFeature.Chat));
        Assert.Equal(FeatureAccess.Full, settings.AccessFor(SubscriptionStatus.Pending, ClientFeature.Training));
        Assert.Equal(FeatureAccess.Full, settings.AccessFor(SubscriptionStatus.Inactive, ClientFeature.Files));
        Assert.Equal([1, 3, 6, 12], settings.DurationPresets);
    }

    [Fact]
    public void The_administrator_sets_rules_and_presets()
    {
        var settings = PlatformSettings.CreateDefault(Now);
        settings.SetSubscriptionRules([12, 1, 6], [(SubscriptionStatus.Expired, ClientFeature.Chat, FeatureAccess.Blocked),
            (SubscriptionStatus.Inactive, ClientFeature.Nutrition, FeatureAccess.ReadOnly)], Now);
        Assert.Equal([1, 6, 12], settings.DurationPresets);
        Assert.Equal(FeatureAccess.Blocked, settings.AccessFor(SubscriptionStatus.Expired, ClientFeature.Chat));
        Assert.Equal(FeatureAccess.ReadOnly, settings.AccessFor(SubscriptionStatus.Inactive, ClientFeature.Nutrition));
        Assert.Equal(FeatureAccess.ReadOnly, settings.AccessFor(SubscriptionStatus.Expired, ClientFeature.Files));

        // Leaving a rule out returns it to its default.
        settings.SetSubscriptionRules([1], [], Now);
        Assert.Equal(FeatureAccess.Full, settings.AccessFor(SubscriptionStatus.Expired, ClientFeature.Chat));
        Assert.Empty(settings.AccessRules);

        Assert.Throws<ArgumentException>(() => settings.SetSubscriptionRules([1], [(SubscriptionStatus.Active, ClientFeature.Chat, FeatureAccess.Blocked)], Now));
        Assert.Throws<ArgumentException>(() => settings.SetSubscriptionRules([], [], Now));
        Assert.Throws<ArgumentException>(() => settings.SetSubscriptionRules([1, 1], [], Now));
        Assert.Throws<ArgumentException>(() => settings.SetSubscriptionRules([121], [], Now));
        Assert.Throws<ArgumentException>(() => settings.SetSubscriptionRules([1], [(SubscriptionStatus.Expired, ClientFeature.Chat, FeatureAccess.Blocked),
            (SubscriptionStatus.Expired, ClientFeature.Chat, FeatureAccess.Full)], Now));
    }

    [Fact]
    public void A_suspension_may_end_on_a_set_day_and_the_platform_suspends_for_overdue_invoices()
    {
        var today = new DateOnly(2026, 11, 23);
        var now = new DateTimeOffset(2026, 11, 23, 9, 0, 0, TimeSpan.Zero);
        var subscription = Subscription.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), today.AddDays(-10), 3, 100m, Guid.NewGuid(), null, 0);

        // P22: the resume date lies after today and before the end.
        Assert.Throws<ArgumentException>(() => subscription.Suspend("Travel", today, now, today));
        Assert.Throws<ArgumentException>(() => subscription.Suspend("Travel", today, now, subscription.EndDate));
        subscription.Suspend("Travel", today, now, today.AddDays(7));
        Assert.Equal(today.AddDays(7), subscription.ResumesOn);
        Assert.False(subscription.ResumeIsDue(today.AddDays(6)));
        Assert.True(subscription.ResumeIsDue(today.AddDays(7)));
        Assert.False(subscription.SuspendForOverdueInvoice(today, now));

        subscription.Resume();
        Assert.Null(subscription.ResumesOn);
        Assert.True(subscription.SuspendForOverdueInvoice(today, now));
        Assert.Equal((SubscriptionStatus.Suspended, true, (string?)null), (subscription.StatusOn(today), subscription.SuspendedForOverdueInvoice, subscription.SuspensionReason));
        subscription.Resume();
        Assert.False(subscription.SuspendedForOverdueInvoice);

        // An ended subscription is left alone.
        var ended = Subscription.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), today.AddMonths(-2), 1, 100m, Guid.NewGuid(), null, 0);
        Assert.False(ended.SuspendForOverdueInvoice(today, now));
    }
}
