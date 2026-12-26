using CoachHub.Application.Clients;
using CoachHub.Application.Coaches;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.ReferenceData;
using CoachHub.Domain.Billing;
using CoachHub.Domain.Clients;
using CoachHub.Domain.ReferenceData;

namespace CoachHub.Application.Billing;

public sealed class BillingService(
    IBillingRepository repository,
    IClientRepository clients,
    IReferenceRepository<PaymentAccount> paymentAccounts,
    IReferenceRepository<Currency> currencies,
    TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<InvoiceResponse>> ListAsync(Guid? clientId, bool overdue, CancellationToken token)
    {
        var invoices = await repository.ListAsync(clientId, overdue ? timeProvider.GetUtcNow() : null, token);
        // Clients can't read the currency list, so each invoice names its currency.
        var codes = new Dictionary<Guid, string>();
        foreach (var id in invoices.Select(x => x.CurrencyId).Distinct()) codes[id] = await CurrencyCodeAsync(id, token);
        return invoices.Select(x => Map(x, codes[x.CurrencyId])).ToArray();
    }
    public Task<InvoiceResponse> CreateAsync(InvoiceInput input, CancellationToken token) =>
        repository.RetryOnConflictAsync(() => CreateOnceAsync(input, token), token);
    public Task<InvoiceResponse> PayAsync(Guid invoiceId, PaymentInput input, CancellationToken token) =>
        repository.RetryOnConflictAsync(() => PayOnceAsync(invoiceId, input, token), token);
    public Task<InvoiceResponse> RefundAsync(Guid paymentId, RefundInput input, CancellationToken token) =>
        repository.RetryOnConflictAsync(() => RefundOnceAsync(paymentId, input, token), token);
    public Task VoidAsync(Guid id, CancellationToken token) =>
        repository.RetryOnConflictAsync(() => VoidOnceAsync(id, token), token);

    private async Task<InvoiceResponse> CreateOnceAsync(InvoiceInput input, CancellationToken token)
    {
        var client = await clients.FindAsync(input.ClientId, token) ?? throw new NotFoundException("Client", input.ClientId);
        int? period = null;
        if (input.SubscriptionId is { } subscriptionId)
        {
            var subscription = await clients.FindSubscriptionAsync(subscriptionId, token);
            if (subscription is null || subscription.ClientId != client.Id)
                throw new NotFoundException("Subscription", subscriptionId);
            CoachOwnership.EnsureSameCoach(client.CoachId, subscription.CoachId, "subscriptionId", "The subscription was sold by another coach.");
            period = PeriodToBill(input.BilledPeriod, subscription, await repository.SubscriptionInvoicesAsync(subscriptionId, token));
        }
        else if (input.BilledPeriod is not null) throw Invalid("Choose the subscription whose period you are billing.");
        if (await currencies.FindAsync(input.CurrencyId, token) is null)
            throw new ValidationException(new Dictionary<string, string[]> { ["currencyId"] = ["The selected currency does not exist."] });
        var now = timeProvider.GetUtcNow();
        var sequence = await repository.NextInvoiceSequenceAsync(client.CoachId, now.Year, token);
        // P23: invalid input answers 400, not 500.
        var invoice = DomainValidation.Run(() => Invoice.Create(client.CoachId, input.ClientId, input.SubscriptionId,
            $"INV-{now.Year}-{sequence:000000}", input.CurrencyId, input.Total, now, input.DueAt, period), "invoice");
        await repository.AddInvoiceAsync(invoice, token); return await MapAsync(invoice, token);
    }
    /// <summary>
    /// The named period, or else the oldest one nobody invoiced, or else the oldest one whose invoice was refunded. A period
    /// has one invoice, and instalments are payments on it, so a second one is refused until the first is voided or refunded in full.
    /// </summary>
    private static int PeriodToBill(int? requested, Subscription subscription, IReadOnlyList<SubscriptionInvoice> invoices)
    {
        if (requested is not { } number)
        {
            var state = SubscriptionPayments.State(subscription.Periods, invoices);
            return state.UnbilledPeriods.Concat(state.RefundedPeriods).Cast<int?>().FirstOrDefault()
                ?? throw new ConflictException("Every period of this subscription already has an invoice. Record payments on that invoice, or void it first.");
        }
        if (subscription.Periods.All(x => x.Number != number)) throw Invalid("The subscription has no such period.");
        if (invoices.Any(x => x.Period == number && x.Status is not (InvoiceStatus.Voided or InvoiceStatus.Refunded)))
            throw new ConflictException("This period already has an invoice. Record payments on that invoice, or void it first.");
        return number;
    }

    private static ValidationException Invalid(string message) => new(new Dictionary<string, string[]> { ["billedPeriod"] = [message] });

    private async Task<InvoiceResponse> PayOnceAsync(Guid invoiceId, PaymentInput input, CancellationToken token)
    {
        var invoice = await RequiredInvoice(invoiceId, token);
        if (input.PaymentAccountId is { } accountId &&
            (await paymentAccounts.FindAsync(accountId, token))?.CoachId != invoice.CoachId)
            throw new ValidationException(new Dictionary<string, string[]> { ["paymentAccountId"] = ["The selected payment account does not exist for this coach."] });
        var payment = Domain(() => Payment.Create(invoice.CoachId, invoiceId, input.PaymentAccountId, input.Amount, input.Reference, timeProvider.GetUtcNow()), "amount");
        Domain(() => invoice.ApplyPayment(input.Amount), "amount");
        await repository.AddPaymentAsync(payment, token); return await MapAsync(invoice, token);
    }
    private async Task<InvoiceResponse> RefundOnceAsync(Guid paymentId, RefundInput input, CancellationToken token)
    {
        var payment = await repository.FindPaymentAsync(paymentId, token) ?? throw new NotFoundException("Payment", paymentId);
        var invoice = await RequiredInvoice(payment.InvoiceId, token);
        Domain(() => payment.RecordRefund(input.Amount, input.Reason, timeProvider.GetUtcNow()), "amount");
        Domain(() => invoice.ApplyRefund(input.Amount), "amount");
        await repository.SaveAsync(token); return await MapAsync(invoice, token);
    }
    private async Task<InvoiceResponse> VoidOnceAsync(Guid id, CancellationToken token)
    {
        var invoice = await RequiredInvoice(id, token);
        Domain(invoice.Void, "invoice");
        await repository.SaveAsync(token); return await MapAsync(invoice, token);
    }
    /// <summary>Domain rules as answers (P23): a bad argument is 400 for its field, a state that forbids the change 409.</summary>
    private static T Domain<T>(Func<T> action, string field)
    {
        try { return DomainValidation.Run(action, field); }
        catch (InvalidOperationException exception) { throw new ConflictException(exception.Message); }
    }

    private static void Domain(Action action, string field) => Domain(() => { action(); return true; }, field);

    private async Task<Invoice> RequiredInvoice(Guid id, CancellationToken token) => await repository.FindInvoiceAsync(id, token) ?? throw new NotFoundException("Invoice", id);
    private async Task<string> CurrencyCodeAsync(Guid currencyId, CancellationToken token) => (await currencies.FindAsync(currencyId, token))?.Code ?? string.Empty;
    private async Task<InvoiceResponse> MapAsync(Invoice invoice, CancellationToken token) => Map(invoice, await CurrencyCodeAsync(invoice.CurrencyId, token));
    private static InvoiceResponse Map(Invoice x, string currencyCode) => new(x.Id, x.ClientId, x.SubscriptionId, x.Number, x.CurrencyId, currencyCode, x.Total, x.Paid, x.Total - x.Paid, x.Status, x.IssuedAt, x.DueAt, x.Payments.Select(p => new PaymentResponse(p.Id, p.PaymentAccountId, p.Amount, p.Status, p.Reference, p.RecordedAt, p.Refunds.Select(r => new RefundResponse(r.Id, r.Amount, r.Reason, r.RecordedAt)).ToArray())).ToArray(), x.BilledPeriod);
}
