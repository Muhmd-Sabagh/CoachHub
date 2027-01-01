using CoachHub.Application.Common.Models;
using CoachHub.Application.Dashboards;
using CoachHub.Application.Notifications;
using CoachHub.Domain.Assessments;
using CoachHub.Domain.Auditing;
using CoachHub.Domain.Auth;
using CoachHub.Domain.Billing;
using CoachHub.Domain.Chat;
using CoachHub.Domain.CheckIns;
using CoachHub.Domain.ClientFiles;
using CoachHub.Domain.Clients;
using CoachHub.Domain.Coaches;
using CoachHub.Domain.CoachPlans;
using CoachHub.Domain.Common;
using CoachHub.Domain.Communications;
using CoachHub.Domain.DietPlanning;
using CoachHub.Domain.FoodTracking;
using CoachHub.Domain.Media;
using CoachHub.Domain.PlanDelivery;
using CoachHub.Domain.GroupMessages;
using CoachHub.Domain.Habits;
using CoachHub.Domain.Progress;
using CoachHub.Domain.ReferenceData;
using CoachHub.Domain.WorkoutPlanning;
using CoachHub.Domain.WorkoutTracking;
using CoachHub.Infrastructure.Billing;
using CoachHub.Infrastructure.Clients;
using CoachHub.Infrastructure.CoachPlans;
using CoachHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoachHub.Infrastructure.Dashboards;

public sealed class DashboardRepository(CoachHubDbContext dbContext, TimeProvider timeProvider) : IDashboardRepository
{
    private const int RecentActivityCount = 15;

    /// <summary>Changes read to build the recent activity. Beyond them the oldest item may count too few.</summary>
    private const int RecentActivityWindow = 500;

    // Account and delivery bookkeeping (sign-ins, session refreshes, notifications) stays in the audit trail but would
    // crowd the coaching changes out of the dashboard's recent activity (P18).
    private static readonly string[] BookkeepingTypes = [nameof(UserSession), nameof(Notification), nameof(GroupMessageRecipient)];

    public Task<IReadOnlyList<RevenueRow>> RevenueRowsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        RevenueQuery.RowsAsync(dbContext, from, to, cancellationToken);

    public async Task<CoachFigures> CoachAsync(DateOnly from, DateOnly to, DateOnly today, DateTimeOffset now, int checkInOpensDaysBefore, CancellationToken cancellationToken)
    {
        // Every query runs under the caller's tenant filters: a coach sees their own clients and records.
        var clients = dbContext.Set<Client>().AsNoTracking().SeekCoach(dbContext);
        var total = await clients.CountAsync(cancellationToken);
        var active = await clients.CountAsync(x => x.IsActive, cancellationToken);
        var statuses = new List<StatusCount>();
        foreach (var status in Enum.GetValues<ClientStatus>())
            statuses.Add(new StatusCount(status, await ClientRepository.WithStatus(clients, status, today).CountAsync(cancellationToken)));

        var openUntil = today.AddDays(checkInOpensDaysBefore);
        var checkIns = new CheckInCounts(
            await dbContext.Set<CheckIn>().AsNoTracking().SeekCoach(dbContext).CountAsync(x => x.Status == CheckInStatus.AwaitingReview, cancellationToken),
            await clients.CountAsync(x => x.IsActive && x.CheckInDueOn != null && x.CheckInDueOn >= today && x.CheckInDueOn <= openUntil, cancellationToken),
            await clients.CountAsync(x => x.IsActive && x.CheckInDueOn != null && x.CheckInDueOn < today, cancellationToken));

        var names = await clients.Where(x => x.IsActive).ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
        var expired = Expired(await CurrentPlansAsync(cancellationToken), names, today);

        var recent = await RecentActivityAsync(clients, cancellationToken);
        // Messages of open chats that the coach has not read, the number the chat list adds up to.
        var unread = await dbContext.Set<Conversation>().AsNoTracking().SeekCoach(dbContext).Where(x => !x.IsArchived)
            .Join(dbContext.Set<ChatMessage>().Where(m => m.Sender == ChatParticipant.Client && m.ReadAt == null), x => x.Id, m => m.ConversationId, (_, m) => m.Id)
            .CountAsync(cancellationToken);
        var overdue = await dbContext.Set<Invoice>().AsNoTracking().SeekCoach(dbContext).Overdue(now)
            .Join(dbContext.Set<Currency>(), x => x.CurrencyId, x => x.Id, (invoice, currency) => new { invoice.CurrencyId, currency.Code, Balance = invoice.Total - invoice.Paid })
            .GroupBy(x => new { x.CurrencyId, x.Code })
            .Select(x => new { x.Key.CurrencyId, x.Key.Code, Count = x.Count(), Balance = x.Sum(i => i.Balance) })
            .OrderBy(x => x.Code).ToArrayAsync(cancellationToken);

        return new CoachFigures(new ClientCounts(total, active, total - active), statuses, checkIns, expired, recent,
            await clients.EndsSoon(dbContext, today).CountAsync(cancellationToken),
            await clients.Quiet(dbContext, timeProvider, today).CountAsync(cancellationToken), unread,
            overdue.Select(x => new OverdueInvoiceLine(x.CurrencyId, x.Code, x.Count, x.Balance)).ToArray());
    }

    private async Task<IReadOnlyList<ActivityItem>> RecentActivityAsync(IQueryable<Client> clients, CancellationToken cancellationToken)
    {
        var audit = await dbContext.Set<AuditEntry>().AsNoTracking().SeekOptionalCoach(dbContext).Where(x => !BookkeepingTypes.Contains(x.EntityType) &&
                // One group message (P33) would fill the list with a line per client; the message itself is listed once.
                !(x.ActorKind == AuditActorKind.System && (x.EntityType == nameof(ChatMessage) || x.EntityType == nameof(Conversation))))
            .OrderByDescending(x => x.OccurredAt).Take(RecentActivityWindow)
            .Select(x => new { x.OccurredAt, x.ActorUserId, x.ActorDisplayName, x.ActorKind, x.EntityType, x.Operation, x.ClientId })
            .ToArrayAsync(cancellationToken);
        var items = audit.GroupBy(x => (x.ActorKind, x.ActorUserId, x.ClientId, x.EntityType, x.Operation, timeProvider.DayOf(x.OccurredAt)))
            .Select(x => (Last: x.First(), Count: x.Count())).Take(RecentActivityCount).ToArray();
        var ids = items.Where(x => x.Last.ClientId is not null).Select(x => x.Last.ClientId!.Value).Distinct().ToArray();
        var names = await clients.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
        return items.Select(x => new ActivityItem(x.Last.OccurredAt, x.Last.ActorDisplayName ?? x.Last.ActorKind.ToString(), x.Last.ActorKind,
            x.Last.EntityType, x.Last.Operation, x.Last.ClientId, x.Last.ClientId is { } id ? names.GetValueOrDefault(id) : null, x.Count)).ToArray();
    }

    public async Task<AdminDashboard> AdminAsync(DateOnly from, DateOnly to, DateOnly today, CancellationToken cancellationToken)
    {
        var start = timeProvider.StartOf(from);
        var end = timeProvider.StartOf(to.AddDays(1));
        // Times are stored in UTC; moved by the reader's offset, their date is the day on the reader's calendar.
        var offset = start.Offset.TotalMinutes;
        var clients = All<Client>();
        var coaches = dbContext.Set<Coach>().AsNoTracking();

        // Activity: accounts that signed in (a session started or refreshed) or changed something (the audit trail).
        var sessionDays = await dbContext.Set<UserSession>().AsNoTracking()
            .Where(x => x.CreatedAt >= start && x.CreatedAt < end)
            .Select(x => new { x.UserId, At = x.CreatedAt.AddMinutes(offset) })
            .Select(x => new { x.UserId, x.At.Year, x.At.Month, x.At.Day }).Distinct().ToArrayAsync(cancellationToken);
        var refreshDays = await dbContext.Set<UserSession>().AsNoTracking()
            .Where(x => x.RotatedAt != null && x.RotatedAt >= start && x.RotatedAt < end)
            .Select(x => new { x.UserId, At = x.RotatedAt!.Value.AddMinutes(offset) })
            .Select(x => new { x.UserId, x.At.Year, x.At.Month, x.At.Day }).Distinct().ToArrayAsync(cancellationToken);
        var auditDays = await All<AuditEntry>()
            .Where(x => x.OccurredAt >= start && x.OccurredAt < end)
            .Select(x => new { x.ActorUserId, At = x.OccurredAt.AddMinutes(offset) })
            .GroupBy(x => new { x.ActorUserId, x.At.Year, x.At.Month, x.At.Day })
            .Select(x => new { x.Key.ActorUserId, x.Key.Year, x.Key.Month, x.Key.Day, Changes = x.Count() }).ToArrayAsync(cancellationToken);
        var active = sessionDays.Select(x => (x.UserId, Day: new DateOnly(x.Year, x.Month, x.Day)))
            .Concat(refreshDays.Select(x => (x.UserId, Day: new DateOnly(x.Year, x.Month, x.Day))))
            .Concat(auditDays.Where(x => x.ActorUserId != null).Select(x => (UserId: x.ActorUserId!.Value, Day: new DateOnly(x.Year, x.Month, x.Day))))
            .Distinct().ToArray();
        var changes = auditDays.GroupBy(x => new DateOnly(x.Year, x.Month, x.Day)).ToDictionary(x => x.Key, x => x.Sum(y => y.Changes));
        var activeByDay = active.ToLookup(x => x.Day);
        var daily = new List<DailyActivity>();
        for (var day = from; day <= to && day <= today; day = day.AddDays(1))
            daily.Add(new DailyActivity(day, activeByDay[day].Count(), changes.GetValueOrDefault(day)));

        var progress =
            await All<WeightEntry>().CountAsync(x => x.Date >= from && x.Date <= to, cancellationToken) +
            await All<BodyFatEntry>().CountAsync(x => x.Date >= from && x.Date <= to, cancellationToken) +
            await All<BodyMeasurement>().CountAsync(x => x.Date >= from && x.Date <= to, cancellationToken) +
            await All<SleepEntry>().CountAsync(x => x.Date >= from && x.Date <= to, cancellationToken) +
            await All<StepsEntry>().CountAsync(x => x.Date >= from && x.Date <= to, cancellationToken) +
            await All<WaterEntry>().CountAsync(x => x.Date >= from && x.Date <= to, cancellationToken) +
            await All<HabitLog>().CountAsync(x => x.Date >= from && x.Date <= to, cancellationToken);
        var usage = new PlatformUsage(
            await All<WorkoutSession>().CountAsync(x => x.CompletedAt >= start && x.CompletedAt < end, cancellationToken),
            await All<FoodLogEntry>().CountAsync(x => x.LoggedAt >= start && x.LoggedAt < end, cancellationToken),
            progress,
            await All<CheckInSubmission>().CountAsync(x => x.SubmittedAt >= start && x.SubmittedAt < end, cancellationToken),
            await All<ChatMessage>().CountAsync(x => x.SentAt >= start && x.SentAt < end, cancellationToken),
            await All<ClientFile>().CountAsync(x => x.SharedAt >= start && x.SharedAt < end, cancellationToken),
            await All<DeliveredPlan>().CountAsync(x => x.DeliveredAt >= start && x.DeliveredAt < end, cancellationToken),
            await All<FormSubmission>().CountAsync(x => x.SubmittedAt >= start && x.SubmittedAt < end, cancellationToken));

        var plans = new List<PlanStatusCount>();
        foreach (var status in Enum.GetValues<CoachPlanStatus>())
            plans.Add(new PlanStatusCount(status, await coaches.WithPlanStatus(dbContext, status, today).CountAsync(cancellationToken)));
        var soon = today.AddDays(EventNotificationScanner.PlanEndingDays);
        var endingSoon = await dbContext.Set<CoachSubscription>()
            .CountAsync(x => x.EndsOn > today && x.EndsOn <= soon && coaches.Any(coach => coach.Id == x.CoachId && coach.IsActive), cancellationToken);
        var revenue = await dbContext.Set<CoachPayment>().Where(x => x.VoidedAt == null && x.PaidOn >= from && x.PaidOn <= to)
            .Join(dbContext.Set<Currency>(), x => x.CurrencyId, x => x.Id, (payment, currency) => new { currency.Code, payment.Amount })
            .GroupBy(x => x.Code).Select(x => new { Code = x.Key, Payments = x.Count(), Amount = x.Sum(y => y.Amount) })
            .OrderBy(x => x.Code).ToArrayAsync(cancellationToken);

        return new AdminDashboard(from, to, today,
            await clients.CountAsync(cancellationToken),
            await coaches.CountAsync(cancellationToken),
            await coaches.CountAsync(x => x.IsActive, cancellationToken),
            active.Select(x => x.UserId).Distinct().Count(),
            new NewUsers(
                await coaches.CountAsync(x => x.CreatedAt >= start && x.CreatedAt < end, cancellationToken),
                await clients.CountAsync(x => x.JoinDate >= from && x.JoinDate <= to, cancellationToken)),
            await All<MediaAsset>().SumAsync(x => x.SizeBytes, cancellationToken),
            plans,
            endingSoon,
            revenue.Select(x => new PlatformRevenueLine(x.Code, x.Payments, x.Amount)).ToArray(),
            daily,
            usage);
    }

    /// <summary>
    /// Deliberately across tenants (P25): an administrator's own scope holds no coach's rows, and the platform dashboard
    /// counts them all. Only counts and sums may leave a query built on this.
    /// </summary>
    private IQueryable<T> All<T>() where T : class => dbContext.Set<T>().IgnoreQueryFilters().AsNoTracking();

    private sealed record CurrentPlan(PlanKind Kind, Guid PlanId, Guid ClientId, string Name, PlanRevisionStatus Status, DateOnly? StartDate, DateOnly? EndDate);

    /// <summary>The current (not archived) version of every client plan.</summary>
    private async Task<IReadOnlyList<CurrentPlan>> CurrentPlansAsync(CancellationToken cancellationToken)
    {
        var diets = await (
            from plan in dbContext.Set<DietPlan>().AsNoTracking()
            where plan.ClientId != null
            join revision in dbContext.Set<DietPlanRevision>().AsNoTracking() on plan.Id equals revision.PlanId
            where revision.Status != PlanRevisionStatus.Archived
            select new CurrentPlan(PlanKind.Diet, plan.Id, plan.ClientId!.Value, plan.NameEn, revision.Status, revision.StartDate, revision.EndDate))
            .ToArrayAsync(cancellationToken);
        var workouts = await (
            from plan in dbContext.Set<WorkoutPlan>().AsNoTracking()
            where plan.ClientId != null
            join revision in dbContext.Set<WorkoutPlanRevision>().AsNoTracking() on plan.Id equals revision.PlanId
            where revision.Status != PlanRevisionStatus.Archived
            select new CurrentPlan(PlanKind.Workout, plan.Id, plan.ClientId!.Value, plan.NameEn, revision.Status, revision.StartDate, revision.EndDate))
            .ToArrayAsync(cancellationToken);
        return [.. diets, .. workouts];
    }

    /// <summary>
    /// Expired programs (§38): for each active client and plan kind, the latest active plan whose end date has passed,
    /// when no active plan of that kind is in force today. Newest first.
    /// </summary>
    private static IReadOnlyList<ExpiredProgram> Expired(IReadOnlyList<CurrentPlan> plans, IReadOnlyDictionary<Guid, string> activeClients, DateOnly today) =>
        plans.Where(x => x.Status == PlanRevisionStatus.Active && activeClients.ContainsKey(x.ClientId))
            .GroupBy(x => (x.ClientId, x.Kind))
            .Where(group => !group.Any(x => (x.StartDate is null || x.StartDate <= today) && (x.EndDate is null || x.EndDate >= today)))
            .Select(group => group.Where(x => x.EndDate < today).MaxBy(x => x.EndDate))
            .Where(x => x is not null)
            .Select(x => new ExpiredProgram(x!.ClientId, activeClients[x.ClientId], x.Kind, x.PlanId, x.Name, x.EndDate!.Value))
            .OrderByDescending(x => x.EndedOn).ThenBy(x => x.ClientName)
            .ToArray();
}
