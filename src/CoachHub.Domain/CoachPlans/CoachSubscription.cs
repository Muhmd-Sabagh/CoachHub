using System.Text.Json.Serialization;
using CoachHub.Domain.Common;

namespace CoachHub.Domain.CoachPlans;

/// <summary>Where a coach stands with the platform on a day.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CoachPlanStatus>))]
public enum CoachPlanStatus
{
    /// <summary>No plan was given: the coach works without limits or an end date.</summary>
    None,
    Trial,
    Active,
    /// <summary>The plan ended and the days of grace run: everything still works.</summary>
    PastDue,
    /// <summary>The days of grace are over: the coach and their clients can read, not write.</summary>
    Ended,
    /// <summary>The administrator switched the coach off: the coach cannot sign in, their clients can read.</summary>
    Suspended
}

/// <summary>
/// A coach's current plan (D8). It keeps its own copy of the name, price and limits, so changing the plan never changes
/// what was sold. A coach has at most one; earlier periods stay in <see cref="CoachPayment"/> and the audit trail.
/// </summary>
public sealed class CoachSubscription : Entity, IPlatformManaged
{
    /// <summary>Days of full use after the end date (owner decision, 2026-12-31).</summary>
    public const int GraceDays = 7;

    public const int MaximumTrialDays = 365;

    private CoachSubscription() { }

    public Guid CoachId { get; private set; }
    public Guid PlanId { get; private set; }
    public string PlanNameEn { get; private set; } = string.Empty;
    public string? PlanNameAr { get; private set; }
    public decimal Price { get; private set; }
    public Guid CurrencyId { get; private set; }
    public int BillingMonths { get; private set; }
    public int? MaxActiveClients { get; private set; }
    public decimal? StorageGigabytes { get; private set; }
    public bool IsTrial { get; private set; }
    public DateOnly StartsOn { get; private set; }

    /// <summary>The first day without the plan, as with client subscriptions.</summary>
    public DateOnly EndsOn { get; private set; }

    public PlanTerms Terms => new(Price, CurrencyId, BillingMonths, MaxActiveClients, StorageGigabytes);

    /// <summary>The first read-only day.</summary>
    public DateOnly ReadOnlyFrom => EndsOn.AddDays(GraceDays);

    /// <summary>
    /// Starts a plan with a free trial. Without trial days the plan is due at once, so the coach has the days of grace
    /// to pay for the first period.
    /// </summary>
    public static CoachSubscription Start(Guid coachId, PlatformPlan plan, int trialDays, DateOnly today)
    {
        if (trialDays is < 0 or > MaximumTrialDays)
            throw new ArgumentException($"A trial has 0 to {MaximumTrialDays} days.", nameof(trialDays));
        var subscription = new CoachSubscription { CoachId = TenantKey.Required(coachId), StartsOn = today };
        subscription.Change(plan, plan.Terms, trialDays > 0, today.AddDays(trialDays));
        return subscription;
    }

    /// <summary>Moves the coach to a plan, or changes their own price, limits or end date.</summary>
    public void Change(PlatformPlan plan, PlanTerms terms, bool isTrial, DateOnly endsOn)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(terms);
        if (endsOn < StartsOn) throw new ArgumentException("The end date cannot be before the start date.", nameof(endsOn));
        terms.Validated();
        // The coach keeps the name they bought until they move to another plan.
        if (PlanId != plan.Id)
        {
            PlanId = plan.Id;
            PlanNameEn = plan.NameEn;
            PlanNameAr = plan.NameAr;
        }
        Price = terms.Price;
        CurrencyId = terms.CurrencyId;
        BillingMonths = terms.BillingMonths;
        MaxActiveClients = terms.MaxActiveClients;
        StorageGigabytes = terms.StorageGigabytes;
        IsTrial = isTrial;
        EndsOn = endsOn;
    }

    /// <summary>
    /// Records money received, for <paramref name="months"/> more (0 only records it). The new period follows the
    /// current one; once the coach is read-only it starts today, so they never pay for days they could not use.
    /// </summary>
    public CoachPayment Pay(decimal amount, DateOnly paidOn, int months, string? reference, DateOnly today, DateTimeOffset now)
    {
        if (months is < 0 or > PlanTerms.MaximumBillingMonths)
            throw new ArgumentException($"A payment covers 0 to {PlanTerms.MaximumBillingMonths} months.", nameof(months));
        if (paidOn > today) throw new ArgumentException("The payment date cannot be in the future.", nameof(paidOn));
        DateOnly? from = months == 0 ? null : today >= ReadOnlyFrom ? today : EndsOn;
        var payment = CoachPayment.Create(this, amount, paidOn, from, from?.AddMonths(months), reference, now);
        if (payment.PeriodEnd is { } end)
        {
            EndsOn = end;
            IsTrial = false;
        }
        return payment;
    }

    /// <summary>
    /// Takes back a payment recorded by mistake. When its period is the latest one, the end date returns to what it was;
    /// otherwise the administrator sets the date.
    /// </summary>
    public void Void(CoachPayment payment, string reason, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(payment);
        if (payment.CoachId != CoachId) throw new ArgumentException("The payment belongs to another coach.", nameof(payment));
        payment.Void(reason, now);
        if (payment.PeriodEnd != EndsOn) return;
        EndsOn = payment.PreviousEndsOn;
        IsTrial = payment.WasTrial;
    }

    /// <summary>The status rule, shared with the queries that only read a few columns.</summary>
    public static CoachPlanStatus StatusOn(DateOnly date, bool coachIsActive, DateOnly? endsOn, bool isTrial) =>
        !coachIsActive ? CoachPlanStatus.Suspended
        : endsOn is not { } end ? CoachPlanStatus.None
        : date >= end.AddDays(GraceDays) ? CoachPlanStatus.Ended
        : date >= end ? CoachPlanStatus.PastDue
        : isTrial ? CoachPlanStatus.Trial
        : CoachPlanStatus.Active;

    /// <summary>Whether a coach with this status, and their clients, may change anything.</summary>
    public static bool CanWrite(CoachPlanStatus status) => status is not (CoachPlanStatus.Ended or CoachPlanStatus.Suspended);
}

/// <summary>
/// Money a coach paid the platform, recorded by hand (D8). This is the platform's revenue (D6). A payment is never
/// edited or deleted, only voided with a reason.
/// </summary>
public sealed class CoachPayment : Entity, IPlatformManaged
{
    public const int MaximumReferenceLength = 200;
    public const int MaximumReasonLength = 500;

    private CoachPayment() { }

    public Guid CoachId { get; private set; }
    public string PlanNameEn { get; private set; } = string.Empty;
    public string? PlanNameAr { get; private set; }
    public decimal Amount { get; private set; }
    public Guid CurrencyId { get; private set; }
    public DateOnly PaidOn { get; private set; }

    /// <summary>The days paid for; null when the payment did not extend the plan. The end is the first day after it.</summary>
    public DateOnly? PeriodStart { get; private set; }
    public DateOnly? PeriodEnd { get; private set; }

    /// <summary>Such as a transfer number.</summary>
    public string? Reference { get; private set; }
    public DateTimeOffset RecordedAt { get; private set; }

    // What voiding restores.
    public DateOnly PreviousEndsOn { get; private set; }
    public bool WasTrial { get; private set; }

    public DateTimeOffset? VoidedAt { get; private set; }
    public string? VoidReason { get; private set; }

    internal static CoachPayment Create(CoachSubscription subscription, decimal amount, DateOnly paidOn,
        DateOnly? periodStart, DateOnly? periodEnd, string? reference, DateTimeOffset now)
    {
        var note = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
        if (note?.Length > MaximumReferenceLength)
            throw new ArgumentException($"A reference has at most {MaximumReferenceLength} characters.", nameof(reference));
        return new CoachPayment
        {
            CoachId = subscription.CoachId,
            PlanNameEn = subscription.PlanNameEn,
            PlanNameAr = subscription.PlanNameAr,
            Amount = Money.Required(amount, nameof(amount)),
            CurrencyId = subscription.CurrencyId,
            PaidOn = paidOn,
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            Reference = note,
            RecordedAt = now,
            PreviousEndsOn = subscription.EndsOn,
            WasTrial = subscription.IsTrial
        };
    }

    internal void Void(string reason, DateTimeOffset now)
    {
        if (VoidedAt is not null) throw new InvalidOperationException("The payment is already voided.");
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("Give a reason.", nameof(reason));
        var text = reason.Trim();
        if (text.Length > MaximumReasonLength) throw new ArgumentException($"A reason has at most {MaximumReasonLength} characters.", nameof(reason));
        VoidedAt = now;
        VoidReason = text;
    }
}
