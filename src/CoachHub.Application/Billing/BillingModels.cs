using CoachHub.Domain.Billing;
using CoachHub.Domain.Clients;

namespace CoachHub.Application.Billing;

/// <param name="BilledPeriod">
/// The period of the subscription to bill: 0 for the original sale, else the renewal's sequence number. Left out, the
/// oldest period without an invoice is billed.
/// </param>
public sealed record InvoiceInput(Guid ClientId, Guid? SubscriptionId, Guid CurrencyId, decimal Total, DateTimeOffset? DueAt, int? BilledPeriod = null);
public sealed record PaymentInput(Guid? PaymentAccountId, decimal Amount, string? Reference);
public sealed record RefundInput(decimal Amount, string Reason);
public sealed record RefundResponse(Guid Id, decimal Amount, string Reason, DateTimeOffset RecordedAt);
public sealed record PaymentResponse(Guid Id, Guid? PaymentAccountId, decimal Amount, PaymentStatus Status, string? Reference, DateTimeOffset RecordedAt, IReadOnlyList<RefundResponse> Refunds);
public sealed record InvoiceResponse(Guid Id, Guid ClientId, Guid? SubscriptionId, string Number, Guid CurrencyId, string CurrencyCode, decimal Total, decimal Paid, decimal Balance, InvoiceStatus Status, DateTimeOffset IssuedAt, DateTimeOffset? DueAt, IReadOnlyList<PaymentResponse> Payments, int? BilledPeriod = null);

public interface IBillingRepository
{
    /// <param name="overdueAt">Only invoices that are overdue at this time (P24); all when left out.</param>
    Task<IReadOnlyList<Invoice>> ListAsync(Guid? clientId, DateTimeOffset? overdueAt, CancellationToken token);
    Task<Invoice?> FindInvoiceAsync(Guid id, CancellationToken token);
    Task<Payment?> FindPaymentAsync(Guid id, CancellationToken token);
    Task AddInvoiceAsync(Invoice invoice, CancellationToken token);
    Task<IReadOnlyList<SubscriptionInvoice>> SubscriptionInvoicesAsync(Guid subscriptionId, CancellationToken token);
    /// <summary>Saves the payment and the invoice it changed together.</summary>
    Task AddPaymentAsync(Payment payment, CancellationToken token);
    Task SaveAsync(CancellationToken token);
    /// <summary>
    /// Runs a read-change-save operation and runs it again from the read when another request changed the same invoice,
    /// or took the same invoice number, in between. The operation must load everything it changes.
    /// </summary>
    Task<T> RetryOnConflictAsync<T>(Func<Task<T>> operation, CancellationToken token);
    /// <summary>Invoice numbers are sequential per coach and year (D7).</summary>
    Task<int> NextInvoiceSequenceAsync(Guid coachId, int year, CancellationToken token);
}
