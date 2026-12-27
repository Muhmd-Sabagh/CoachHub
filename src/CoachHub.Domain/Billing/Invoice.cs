using System.Text.Json.Serialization;
using CoachHub.Domain.Common;

namespace CoachHub.Domain.Billing;

[JsonConverter(typeof(JsonStringEnumConverter<InvoiceStatus>))]
public enum InvoiceStatus { Draft, Issued, PartiallyPaid, Paid, Voided, Refunded }
[JsonConverter(typeof(JsonStringEnumConverter<PaymentStatus>))]
public enum PaymentStatus { Pending, Settled, Failed, Refunded, PartiallyRefunded }

public sealed class Invoice : Entity, ITenantOwned
{
    private Invoice() { }
    /// <summary>The coach who issued the invoice. Never changes (D7).</summary>
    public Guid CoachId { get; private set; }
    public Guid ClientId { get; private set; }
    public Guid? SubscriptionId { get; private set; }
    /// <summary>
    /// The period of the subscription this invoice bills: 0 for the original sale, else the renewal's sequence number.
    /// A period has one invoice that isn't voided or refunded in full. Null without a subscription, and on older invoices whose period is unclear.
    /// </summary>
    public int? BilledPeriod { get; private set; }
    public string Number { get; private set; } = string.Empty;
    public Guid CurrencyId { get; private set; }
    public decimal Total { get; private set; }
    public decimal Paid { get; private set; }
    public InvoiceStatus Status { get; private set; }
    public DateTimeOffset IssuedAt { get; private set; }
    public DateTimeOffset? DueAt { get; private set; }
    public IReadOnlyCollection<Payment> Payments => _payments;
    private readonly List<Payment> _payments = [];

    public static Invoice Create(Guid coachId, Guid clientId, Guid? subscriptionId, string number, Guid currencyId,
        decimal total, DateTimeOffset issuedAt, DateTimeOffset? dueAt, int? billedPeriod = null)
    {
        if (clientId == Guid.Empty || currencyId == Guid.Empty) throw new ArgumentException("Client and currency are required.");
        number = Required(number, 50, nameof(number));
        Money.Required(total, nameof(total));
        if (dueAt < issuedAt) throw new ArgumentException("Due date cannot precede issue date.", nameof(dueAt));
        if (billedPeriod is < 0 || billedPeriod is not null != subscriptionId is not null)
            throw new ArgumentException("An invoice for a subscription names the period it bills.", nameof(billedPeriod));
        return new() { CoachId = TenantKey.Required(coachId), ClientId = clientId, SubscriptionId = subscriptionId, BilledPeriod = billedPeriod, Number = number,
            CurrencyId = currencyId, Total = total, IssuedAt = issuedAt, DueAt = dueAt, Status = InvoiceStatus.Issued };
    }

    public void ApplyPayment(decimal amount)
    {
        if (Status is InvoiceStatus.Voided or InvoiceStatus.Refunded) throw new InvalidOperationException("Invoice cannot accept payments.");
        Money.Required(amount, nameof(amount));
        if (Paid + amount > Total) throw new ArgumentOutOfRangeException(nameof(amount), "The payment is more than the balance due.");
        Paid += amount;
        Status = Paid == Total ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid;
    }

    public void ApplyRefund(decimal amount)
    {
        Money.Required(amount, nameof(amount));
        if (amount > Paid) throw new ArgumentOutOfRangeException(nameof(amount), "The refund is more than what is left of the payment.");
        Paid -= amount;
        Status = Paid == 0 ? InvoiceStatus.Refunded : InvoiceStatus.PartiallyPaid;
    }

    public void Void()
    {
        // A refunded invoice keeps its status: it says that money came in and went back.
        if (Status == InvoiceStatus.Refunded) throw new InvalidOperationException("A refunded invoice cannot be voided.");
        if (Paid != 0) throw new InvalidOperationException("A paid invoice cannot be voided.");
        Status = InvoiceStatus.Voided;
    }

    private static string Required(string value, int max, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
        value = value.Trim();
        if (value.Length > max) throw new ArgumentOutOfRangeException(name);
        return value;
    }
}
