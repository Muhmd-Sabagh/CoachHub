using CoachHub.Domain.Auditing;
using CoachHub.Domain.Clients;
using CoachHub.Domain.CoachPlans;
using CoachHub.Domain.Common;

namespace CoachHub.Application.Dashboards;

/// <summary>A dashboard period, by default the last 30 days; at most 366 days.</summary>
public sealed record DashboardQuery
{
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
}

/// <summary>
/// Revenue (D6) for one group and currency: payments settled in the period minus refunds recorded in the period.
/// A refund counts when it is recorded, even for an earlier payment, so a period's net can be negative.
/// </summary>
public sealed record RevenueLine(
    string Key,
    Guid? Id,
    string Label,
    string CurrencyCode,
    int Payments,
    int Refunds,
    decimal Settled,
    decimal Refunded,
    decimal Net);

/// <summary>A settled payment (positive) or a refund, with what it can be grouped by.</summary>
public sealed record RevenueRow(
    Guid CoachId,
    string CoachName,
    Guid CurrencyId,
    string CurrencyCode,
    Guid? PackageId,
    string PackageName,
    Guid? PaymentAccountId,
    string PaymentAccountName,
    decimal Amount,
    bool IsRefund);

public sealed record ClientCounts(int Total, int Active, int Inactive);

public sealed record StatusCount(ClientStatus Status, int Count);

/// <summary>Check-ins waiting for the coach, open now (due within the window), and overdue.</summary>
public sealed record CheckInCounts(int AwaitingReview, int Due, int Overdue);

/// <summary>A client's active plan whose program end date has passed with no other plan of its kind in force.</summary>
public sealed record ExpiredProgram(Guid ClientId, string ClientName, PlanKind Kind, Guid PlanId, string PlanName, DateOnly EndedOn);

/// <summary>
/// A recent change from the audit trail (D2). Changes of the same kind that one person made on one day, to one client or to none, are
/// one item (P24): <paramref name="Count"/> says how many, <paramref name="At"/> when the last one was.
/// </summary>
public sealed record ActivityItem(
    DateTimeOffset At,
    string Actor,
    AuditActorKind ActorKind,
    string EntityType,
    AuditOperation Operation,
    Guid? ClientId,
    string? ClientName,
    int Count = 1);

/// <summary>Invoices past their due date with an amount still to pay, in one currency (P24). Currencies are never added up.</summary>
public sealed record OverdueInvoiceLine(Guid CurrencyId, string CurrencyCode, int Count, decimal Balance);

/// <summary>The coach dashboard (§38) with revenue (D6). Status counts link to the filtered client list.</summary>
public sealed record CoachDashboard(
    DateOnly From,
    DateOnly To,
    DateOnly AsOf,
    ClientCounts Clients,
    IReadOnlyList<StatusCount> Statuses,
    CheckInCounts CheckIns,
    int ExpiredProgramCount,
    IReadOnlyList<ExpiredProgram> ExpiredPrograms,
    IReadOnlyList<ActivityItem> RecentActivity,
    IReadOnlyList<RevenueLine> Revenue,
    int EndingSoonCount,
    int QuietCount,
    int UnreadMessageCount,
    int OverdueInvoiceCount,
    IReadOnlyList<OverdueInvoiceLine> OverdueInvoices);

public sealed record NewUsers(int Coaches, int Clients);

/// <summary>One day of user activity: accounts that signed in or changed something, and the changes made.</summary>
public sealed record DailyActivity(DateOnly Date, int ActiveUsers, int Changes);

/// <summary>What the platform was used for in the period.</summary>
public sealed record PlatformUsage(
    int WorkoutsLogged,
    int FoodEntries,
    int ProgressEntries,
    int CheckInsSent,
    int ChatMessages,
    int FilesShared,
    int PlansDelivered,
    int FormSubmissions);

/// <summary>How many coaches have a plan status today.</summary>
public sealed record PlanStatusCount(CoachPlanStatus Status, int Count);

/// <summary>What coaches paid the platform in the period, in one currency (D6, D8). Voided payments don't count.</summary>
public sealed record PlatformRevenueLine(string CurrencyCode, int Payments, decimal Amount);

/// <summary>
/// The administrator dashboard (§48, P25): counts across the platform. It never names a client. Its revenue is
/// what coaches pay the platform (P26); what clients pay their coaches is the coaches' own business, so it isn't here.
/// </summary>
public sealed record AdminDashboard(
    DateOnly From,
    DateOnly To,
    DateOnly AsOf,
    int Clients,
    int Coaches,
    int ActiveCoaches,
    int ActiveUsers,
    NewUsers NewUsers,
    long StorageBytes,
    IReadOnlyList<PlanStatusCount> Plans,
    int PlansEndingSoon,
    IReadOnlyList<PlatformRevenueLine> Revenue,
    IReadOnlyList<DailyActivity> UserActivity,
    PlatformUsage Usage);

/// <summary>The coach figures, before revenue is summarised.</summary>
public sealed record CoachFigures(
    ClientCounts Clients,
    IReadOnlyList<StatusCount> Statuses,
    CheckInCounts CheckIns,
    IReadOnlyList<ExpiredProgram> ExpiredPrograms,
    IReadOnlyList<ActivityItem> RecentActivity,
    int EndingSoon,
    int Quiet,
    int UnreadMessages,
    IReadOnlyList<OverdueInvoiceLine> OverdueInvoices);

public interface IDashboardRepository
{
    /// <summary>Payments settled and refunds recorded in the period, within the caller's tenant.</summary>
    Task<IReadOnlyList<RevenueRow>> RevenueRowsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);
    Task<CoachFigures> CoachAsync(DateOnly from, DateOnly to, DateOnly today, DateTimeOffset now, int checkInOpensDaysBefore, CancellationToken cancellationToken);

    /// <summary>Counts of every coach's records; no names and no values.</summary>
    Task<AdminDashboard> AdminAsync(DateOnly from, DateOnly to, DateOnly today, CancellationToken cancellationToken);
}
