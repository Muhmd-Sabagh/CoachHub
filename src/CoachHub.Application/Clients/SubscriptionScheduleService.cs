using CoachHub.Domain.Clients;

namespace CoachHub.Application.Clients;

/// <summary>Reads and saves the subscriptions the scheduled pass changes (P22). Runs as system work, across coaches.</summary>
public interface ISubscriptionScheduleRepository
{
    Task<OverdueSuspensionRules> OverdueSuspensionRulesAsync(CancellationToken cancellationToken);

    /// <summary>Suspended subscriptions whose resume date is on or before <paramref name="today"/> (tracked).</summary>
    Task<IReadOnlyList<Subscription>> ListResumeDueAsync(DateOnly today, CancellationToken cancellationToken);

    /// <summary>
    /// Subscriptions with an issued or partly paid invoice that fell due on or before <paramref name="dueBy"/> (tracked):
    /// those <paramref name="coaches"/> sold, or with <paramref name="others"/> those of every other coach.
    /// </summary>
    Task<IReadOnlyList<Subscription>> ListWithOverdueInvoicesAsync(
        DateTimeOffset dueBy, IReadOnlyCollection<Guid> coaches, bool others, CancellationToken cancellationToken);

    /// <summary>Subscriptions the platform suspended for an overdue invoice (tracked).</summary>
    Task<IReadOnlyList<Subscription>> ListSuspendedForOverdueAsync(CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Days after an invoice's due date before its subscription is suspended (null never suspends): the Administrator's
/// default, and the coaches who chose their own (P29).
/// </summary>
public sealed record OverdueSuspensionRules(int? DefaultDays, IReadOnlyDictionary<Guid, int?> OwnDays);

/// <summary>
/// The scheduled subscription pass (P22, hourly): suspensions with a resume date that has come end; with the
/// overdue rule of the coach who sold it on, subscriptions with an invoice overdue by the set days are suspended, and those it
/// suspended run again once no invoice is overdue. Every change is audited like any other.
/// </summary>
public sealed class SubscriptionScheduleService(ISubscriptionScheduleRepository repository, TimeProvider timeProvider)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        foreach (var subscription in await repository.ListResumeDueAsync(today, cancellationToken))
            if (subscription.ResumeIsDue(today)) subscription.Resume();

        var overdue = new HashSet<Guid>();
        async Task SuspendAsync(int days, IReadOnlyCollection<Guid> coaches, bool others)
        {
            foreach (var subscription in await repository.ListWithOverdueInvoicesAsync(now.AddDays(-days), coaches, others, cancellationToken))
            {
                subscription.SuspendForOverdueInvoice(today, now);
                overdue.Add(subscription.Id);
            }
        }
        var rules = await repository.OverdueSuspensionRulesAsync(cancellationToken);
        if (rules.DefaultDays is { } defaultDays) await SuspendAsync(defaultDays, rules.OwnDays.Keys.ToArray(), others: true);
        foreach (var group in rules.OwnDays.Where(x => x.Value is not null).GroupBy(x => x.Value!.Value, x => x.Key))
            await SuspendAsync(group.Key, group.ToArray(), others: false);
        // With the rule off nothing is overdue, so the platform's own suspensions end too.
        foreach (var subscription in await repository.ListSuspendedForOverdueAsync(cancellationToken))
            if (!overdue.Contains(subscription.Id)) subscription.Resume();
        await repository.SaveChangesAsync(cancellationToken);
    }
}
