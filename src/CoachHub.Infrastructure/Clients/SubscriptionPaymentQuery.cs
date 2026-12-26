using CoachHub.Domain.Billing;
using CoachHub.Domain.Clients;
using CoachHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoachHub.Infrastructure.Clients;

/// <summary>The payment state of many subscriptions at once, for the client page and the platform export.</summary>
internal static class SubscriptionPaymentQuery
{
    public static async Task<IReadOnlyDictionary<Guid, SubscriptionPaymentState>> RunAsync(
        CoachHubDbContext dbContext, IReadOnlyCollection<Guid> subscriptionIds, CancellationToken cancellationToken)
    {
        if (subscriptionIds.Count == 0) return new Dictionary<Guid, SubscriptionPaymentState>();
        var subscriptions = await dbContext.Set<Subscription>().AsNoTracking().Include(x => x.Renewals)
            .Where(x => subscriptionIds.Contains(x.Id)).ToArrayAsync(cancellationToken);
        var invoices = (await dbContext.Set<Invoice>().AsNoTracking()
            .Where(x => x.SubscriptionId != null && subscriptionIds.Contains(x.SubscriptionId.Value))
            .Select(x => new { Id = x.SubscriptionId!.Value, Invoice = new SubscriptionInvoice(x.Total, x.Paid, x.Status, x.BilledPeriod, x.IssuedAt) })
            .ToArrayAsync(cancellationToken)).ToLookup(x => x.Id, x => x.Invoice);
        return subscriptions.ToDictionary(x => x.Id, x => SubscriptionPayments.State(x.Periods, invoices[x.Id]));
    }
}
