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

/// <summary>A subscription's payment status and the numbers of its periods that nobody invoiced yet, oldest first.</summary>
public sealed record SubscriptionPaymentState(SubscriptionPaymentStatus Status, IReadOnlyList<int> UnbilledPeriods);

/// <summary>A subscription's payment status from its periods and invoices (§57). Pure.</summary>
public static class SubscriptionPayments
{
    /// <summary>
    /// Voided and draft invoices do not count. No invoice without any. Otherwise, while a period has no invoice, the
    /// subscription is Partially paid when something was paid, else Unpaid. With every period invoiced it is Refunded
    /// when every invoice was refunded, Paid when the payments cover the totals, and else Partially paid or Unpaid.
    /// </summary>
    public static SubscriptionPaymentState State(IEnumerable<SubscriptionPeriod> periods, IEnumerable<SubscriptionInvoice> invoices)
    {
        var counted = invoices.Where(Counts).ToArray();
        var unbilled = Unbilled(periods, counted);
        return new(Status(counted, unbilled.Count > 0), unbilled);
    }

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
    /// of them was issued, and at least one period each.
    /// </summary>
    private static IReadOnlyList<int> Unbilled(IEnumerable<SubscriptionPeriod> periods, SubscriptionInvoice[] counted)
    {
        var billed = counted.Where(x => x.Period is not null).Select(x => x.Period!.Value).ToHashSet();
        var unnamed = counted.Where(x => x.Period is null).ToArray();
        var open = periods.Where(x => x.Price > 0 && !billed.Contains(x.Number)).OrderBy(x => x.Number).ToArray();
        if (unnamed.Length > 0)
        {
            var last = unnamed.Max(x => x.IssuedAt);
            var existed = open.Count(x => x.RecordedAt is null || x.RecordedAt <= last);
            open = [.. open.Skip(Math.Max(existed, unnamed.Length))];
        }
        return [.. open.Select(x => x.Number)];
    }

    private static bool Counts(SubscriptionInvoice invoice) => invoice.Status is not (InvoiceStatus.Voided or InvoiceStatus.Draft);
}
