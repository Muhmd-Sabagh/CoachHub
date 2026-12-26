using CoachHub.Domain.Billing;

namespace CoachHub.Domain.Clients;

/// <summary>
/// A stretch of a subscription that is sold once and billed once: the original sale (number
/// <see cref="OriginalSale"/>) or a renewal (its sequence number, which starts at 1).
/// </summary>
/// <param name="RecordedAt">When the renewal was recorded; null for the original sale.</param>
public sealed record SubscriptionPeriod(int Number, decimal Price, DateTimeOffset? RecordedAt)
{
    public const int OriginalSale = 0;
}

/// <summary>An invoice of a subscription; <paramref name="Period"/> is null when it doesn't say which period it bills.</summary>
public sealed record SubscriptionInvoice(decimal Total, decimal Paid, InvoiceStatus Status, int? Period, DateTimeOffset IssuedAt);

/// <summary>A subscription's payment status and two lists of its period numbers, oldest first.</summary>
/// <param name="UnbilledPeriods">The periods nobody invoiced yet.</param>
/// <param name="RefundedPeriods">The periods whose invoice was refunded in full. They count as billed, and may be billed again.</param>
public sealed record SubscriptionPaymentState(
    SubscriptionPaymentStatus Status, IReadOnlyList<int> UnbilledPeriods, IReadOnlyList<int> RefundedPeriods);

/// <summary>A subscription's payment status from its periods and invoices (§57). Pure.</summary>
public static class SubscriptionPayments
{
    /// <summary>
    /// Voided and draft invoices do not count. No invoice without any. Otherwise, while a period has no invoice, the
    /// subscription is Partially paid when something was paid, else Unpaid. With every period invoiced it is Refunded
    /// when every invoice was refunded, Paid when the payments cover the totals, and else Partially paid or Unpaid.
    /// A refunded invoice counts until its period is billed again.
    /// </summary>
    public static SubscriptionPaymentState State(IEnumerable<SubscriptionPeriod> periods, IEnumerable<SubscriptionInvoice> invoices)
    {
        var counted = invoices.Where(Counts).ToArray();
        var all = periods.OrderBy(x => x.Number).ToArray();
        var unbilled = Unbilled(all, counted);
        var replaced = Replaced(all, counted);
        var owed = counted.Where(x => !replaced.Contains(x)).ToArray();
        return new(Status(owed, unbilled.Count > 0), unbilled, Refunded(all, counted, owed));
    }

    /// <summary>
    /// The refunded invoices whose period has another invoice that wasn't refunded. One that names no period is replaced by
    /// a later invoice for a period that existed when it was issued, one for one.
    /// </summary>
    private static HashSet<SubscriptionInvoice> Replaced(SubscriptionPeriod[] periods, SubscriptionInvoice[] counted)
    {
        var replaced = new HashSet<SubscriptionInvoice>(ReferenceEqualityComparer.Instance);
        var live = counted.Where(x => x.Period is not null && x.Status != InvoiceStatus.Refunded).OrderBy(x => x.IssuedAt).ToList();
        foreach (var refunded in counted.Where(x => x.Status == InvoiceStatus.Refunded).OrderBy(x => x.Period is null).ThenBy(x => x.IssuedAt))
        {
            var successor = live.Find(x => refunded.Period is { } number
                ? x.Period == number
                : x.IssuedAt > refunded.IssuedAt && periods.Any(p => p.Number == x.Period && Existed(p, refunded.IssuedAt)));
            if (successor is null) continue;
            replaced.Add(refunded);
            if (refunded.Period is null) live.Remove(successor);
        }
        return replaced;
    }

    /// <summary>The periods to bill again: those a refunded invoice names, or may bill when it names none.</summary>
    private static IReadOnlyList<int> Refunded(SubscriptionPeriod[] periods, SubscriptionInvoice[] counted, SubscriptionInvoice[] owed)
    {
        var live = counted.Where(x => x.Status != InvoiceStatus.Refunded && x.Period is not null).Select(x => x.Period!.Value).ToHashSet();
        var refunded = owed.Where(x => x.Status == InvoiceStatus.Refunded).ToArray();
        return [.. periods.Where(period => period.Price > 0 && !live.Contains(period.Number) && refunded.Any(x =>
            x.Period == period.Number || x.Period is null && Existed(period, x.IssuedAt))).Select(x => x.Number)];
    }

    private static bool Existed(SubscriptionPeriod period, DateTimeOffset at) => period.RecordedAt is null || period.RecordedAt <= at;

    private static SubscriptionPaymentStatus Status(SubscriptionInvoice[] counted, bool periodUnbilled)
    {
        if (counted.Length == 0) return SubscriptionPaymentStatus.NoInvoice;
        var paid = counted.Sum(x => x.Paid);
        if (!periodUnbilled)
        {
            if (counted.All(x => x.Status == InvoiceStatus.Refunded)) return SubscriptionPaymentStatus.Refunded;
            if (paid >= counted.Sum(x => x.Total)) return SubscriptionPaymentStatus.Paid;
        }
        return paid > 0 ? SubscriptionPaymentStatus.PartiallyPaid : SubscriptionPaymentStatus.Unpaid;
    }

    /// <summary>
    /// The periods with a price and no invoice. Invoices from before periods were recorded may not name theirs. They get
    /// the benefit of the doubt, so that nobody who paid turns unpaid: they cover every period that existed when the last
    /// of them was issued, at least one period each, and as many as it takes for the prices to reach their totals (a client
    /// who paid two periods ahead with one invoice).
    /// </summary>
    private static IReadOnlyList<int> Unbilled(SubscriptionPeriod[] periods, SubscriptionInvoice[] counted)
    {
        var billed = counted.Where(x => x.Period is not null).Select(x => x.Period!.Value).ToHashSet();
        var unnamed = counted.Where(x => x.Period is null).ToArray();
        var open = periods.Where(x => x.Price > 0 && !billed.Contains(x.Number)).ToArray();
        if (unnamed.Length > 0)
        {
            var last = unnamed.Max(x => x.IssuedAt);
            var covered = Math.Max(open.Count(x => Existed(x, last)), unnamed.Length);
            var total = unnamed.Sum(x => x.Total);
            while (covered < open.Length && open.Take(covered).Sum(x => x.Price) < total) covered++;
            open = [.. open.Skip(covered)];
        }
        return [.. open.Select(x => x.Number)];
    }

    private static bool Counts(SubscriptionInvoice invoice) => invoice.Status is not (InvoiceStatus.Voided or InvoiceStatus.Draft);
}
