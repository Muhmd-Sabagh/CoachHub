using CoachHub.Domain.CoachPlans;

namespace CoachHub.Application.CoachPlans;

public sealed record PlatformPlanResponse(
    Guid Id,
    string NameEn,
    string? NameAr,
    decimal Price,
    Guid CurrencyId,
    string CurrencyCode,
    int BillingMonths,
    int? MaxActiveClients,
    decimal? StorageGigabytes,
    bool IsActive,
    int CoachCount);

public sealed record PlatformPlanInput(
    string NameEn,
    string? NameAr,
    decimal Price,
    Guid CurrencyId,
    int BillingMonths,
    int? MaxActiveClients,
    decimal? StorageGigabytes,
    bool IsActive);

/// <summary>What a coach uses of their limits.</summary>
public sealed record CoachUsage(int ActiveClients, long StorageBytes);

public sealed record CoachPaymentResponse(
    Guid Id,
    string PlanNameEn,
    string? PlanNameAr,
    decimal Amount,
    string CurrencyCode,
    DateOnly PaidOn,
    DateOnly? PeriodStart,
    DateOnly? PeriodEnd,
    string? Reference,
    DateTimeOffset RecordedAt,
    DateTimeOffset? VoidedAt,
    string? VoidReason);

/// <summary>A coach's own terms. <paramref name="ReadOnlyFrom"/> is the first day after the days of grace.</summary>
public sealed record CoachSubscriptionResponse(
    Guid PlanId,
    string PlanNameEn,
    string? PlanNameAr,
    decimal Price,
    Guid CurrencyId,
    string CurrencyCode,
    int BillingMonths,
    int? MaxActiveClients,
    decimal? StorageGigabytes,
    bool IsTrial,
    DateOnly StartsOn,
    DateOnly EndsOn,
    DateOnly ReadOnlyFrom);

/// <summary>A coach's plan, use and payments: the administrator's dialog and the coach's own "My plan" page.</summary>
public sealed record CoachPlanResponse(
    CoachPlanStatus Status,
    CoachSubscriptionResponse? Subscription,
    CoachUsage Usage,
    IReadOnlyList<CoachPaymentResponse> Payments);

/// <summary>
/// The coach's terms. The plan gives the name; the price, limits and end date are the coach's own, so a special price
/// needs no special plan.
/// </summary>
public sealed record CoachSubscriptionInput(
    Guid PlanId,
    decimal Price,
    Guid CurrencyId,
    int BillingMonths,
    int? MaxActiveClients,
    decimal? StorageGigabytes,
    bool IsTrial,
    DateOnly EndsOn);

/// <param name="Months">How many months the payment adds; 0 records it without moving the end date.</param>
public sealed record CoachPaymentInput(decimal Amount, DateOnly PaidOn, int Months, string? Reference);

public sealed record VoidCoachPaymentInput(string Reason);

/// <summary>What the access rules and the limits need to know about a coach.</summary>
public sealed record CoachStanding(bool IsActive, DateOnly? EndsOn, bool IsTrial, int? MaxActiveClients, decimal? StorageGigabytes)
{
    public CoachPlanStatus StatusOn(DateOnly date) => CoachSubscription.StatusOn(date, IsActive, EndsOn, IsTrial);
}

public interface ICoachPlanRepository
{
    Task<IReadOnlyList<PlatformPlan>> ListPlansAsync(CancellationToken cancellationToken);
    Task<PlatformPlan?> FindPlanAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyDictionary<Guid, int>> CoachesPerPlanAsync(CancellationToken cancellationToken);
    Task<bool> CoachExistsAsync(Guid coachId, CancellationToken cancellationToken);
    Task<CoachSubscription?> FindSubscriptionAsync(Guid coachId, CancellationToken cancellationToken);

    /// <summary>The coach's payments, newest first.</summary>
    Task<IReadOnlyList<CoachPayment>> ListPaymentsAsync(Guid coachId, CancellationToken cancellationToken);

    /// <summary>The codes of the currencies, by ID.</summary>
    Task<IReadOnlyDictionary<Guid, string>> CurrencyCodesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The coach's standing, read whoever asks: a client's request depends on it too, and clients can't read the plan.
    /// Null for an unknown coach.
    /// </summary>
    Task<CoachStanding?> StandingAsync(Guid coachId, CancellationToken cancellationToken);

    /// <summary>Totals only, read whoever asks.</summary>
    Task<int> CountActiveClientsAsync(Guid coachId, CancellationToken cancellationToken);
    Task<long> SumStorageAsync(Guid coachId, CancellationToken cancellationToken);

    void Add(PlatformPlan plan);
    void Add(CoachSubscription subscription);
    void Add(CoachPayment payment);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
