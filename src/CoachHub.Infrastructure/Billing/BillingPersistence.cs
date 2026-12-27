using CoachHub.Application.Billing;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Domain.Billing;
using CoachHub.Domain.Clients;
using CoachHub.Domain.ReferenceData;
using CoachHub.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoachHub.Infrastructure.Billing;

public sealed class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    internal const string NumberIndex = "IX_Invoices_CoachId_Number";
    internal const string PeriodIndex = "IX_Invoices_SubscriptionId_BilledPeriod";

    public void Configure(EntityTypeBuilder<Invoice> b)
    {
        // Every payment, refund and void changes the invoice row, so its version guards the payments and refunds too.
        b.Property<byte[]>("RowVersion").IsRowVersion();
        b.ToTable("Invoices"); b.HasKey(x => x.Id); b.Property(x => x.Number).HasMaxLength(50).IsRequired(); b.HasIndex(x => new { x.CoachId, x.Number }).IsUnique().HasDatabaseName(NumberIndex);
        b.Property(x => x.Total).HasPrecision(18, 2); b.Property(x => x.Paid).HasPrecision(18, 2); b.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
        b.HasIndex(x => new { x.ClientId, x.IssuedAt }); b.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Subscription>().WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Currency>().WithMany().HasForeignKey(x => x.CurrencyId).OnDelete(DeleteBehavior.Restrict);
        // One invoice per period, also when two are created at once. A voided or refunded invoice makes room for another.
        b.HasIndex(x => new { x.SubscriptionId, x.BilledPeriod }).IsUnique().HasDatabaseName(PeriodIndex)
            .HasFilter("[SubscriptionId] IS NOT NULL AND [BilledPeriod] IS NOT NULL AND [Status] <> N'Voided' AND [Status] <> N'Refunded'");
        b.HasIndex(x => x.SubscriptionId);
        b.HasMany(x => x.Payments).WithOne().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        b.Navigation(x => x.Payments).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
public sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> b)
    {
        b.ToTable("Payments"); b.HasKey(x => x.Id); b.Property(x => x.Amount).HasPrecision(18, 2); b.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.Reference).HasMaxLength(200); b.HasIndex(x => x.RecordedAt); b.HasOne<PaymentAccount>().WithMany().HasForeignKey(x => x.PaymentAccountId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Refunds).WithOne().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict); b.Navigation(x => x.Refunds).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
public sealed class RefundConfiguration : IEntityTypeConfiguration<Refund>
{
    // Refunds are added through their payment; the key is set by the domain, so EF must not treat them as existing rows.
    public void Configure(EntityTypeBuilder<Refund> b) { b.ToTable("Refunds"); b.HasKey(x => x.Id); b.Property(x => x.Id).ValueGeneratedNever(); b.Property(x => x.Amount).HasPrecision(18, 2); b.Property(x => x.Reason).HasMaxLength(500); b.HasIndex(x => x.RecordedAt); }
}

/// <summary>The one definition of an overdue invoice: the automatic suspension (P22), the dashboard and the billing filter (P24) share it.</summary>
internal static class OverdueInvoices
{
    /// <summary>Invoices with an amount still to pay that fell due on or before <paramref name="dueBy"/>.</summary>
    public static IQueryable<Invoice> Overdue(this IQueryable<Invoice> invoices, DateTimeOffset dueBy) =>
        invoices.Where(x => x.DueAt != null && x.DueAt <= dueBy && (x.Status == InvoiceStatus.Issued || x.Status == InvoiceStatus.PartiallyPaid));
}

public sealed class BillingRepository(CoachHubDbContext db) : IBillingRepository
{
    public async Task<IReadOnlyList<Invoice>> ListAsync(Guid? clientId, DateTimeOffset? overdueAt, CancellationToken token)
    {
        var query = db.Set<Invoice>().AsNoTracking().Include(x => x.Payments).ThenInclude(x => x.Refunds).AsQueryable();
        if (clientId.HasValue) query = query.Where(x => x.ClientId == clientId);
        if (overdueAt is { } now) query = query.Overdue(now);
        return await query.OrderByDescending(x => x.IssuedAt).Take(200).ToArrayAsync(token);
    }
    public Task<Invoice?> FindInvoiceAsync(Guid id, CancellationToken token) => db.Set<Invoice>().Include(x => x.Payments).ThenInclude(x => x.Refunds).SingleOrDefaultAsync(x => x.Id == id, token);
    public async Task<IReadOnlyList<SubscriptionInvoice>> SubscriptionInvoicesAsync(Guid subscriptionId, CancellationToken token) =>
        await db.Set<Invoice>().AsNoTracking().Where(x => x.SubscriptionId == subscriptionId)
            .Select(x => new SubscriptionInvoice(x.Total, x.Paid, x.Status, x.BilledPeriod, x.IssuedAt)).ToArrayAsync(token);
    public Task<Payment?> FindPaymentAsync(Guid id, CancellationToken token) => db.Set<Payment>().Include(x => x.Refunds).SingleOrDefaultAsync(x => x.Id == id, token);
    public async Task AddInvoiceAsync(Invoice invoice, CancellationToken token) { db.Add(invoice); await db.SaveChangesAsync(token); }
    public async Task AddPaymentAsync(Payment payment, CancellationToken token) { db.Add(payment); await db.SaveChangesAsync(token); }
    public Task SaveAsync(CancellationToken token) => db.SaveChangesAsync(token);

    public async Task<T> RetryOnConflictAsync<T>(Func<Task<T>> operation, CancellationToken token)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await operation();
            }
            catch (Exception exception) when (IsConflict(exception))
            {
                if (attempt == MaximumAttempts)
                    throw new ConflictException("The entry was changed at the same time. Reload and try again.");
                // Nothing was saved: drop the stale rows and the unsaved changes (audit entries included) and read again.
                db.ChangeTracker.Clear();
                await Task.Delay(Random.Shared.Next(10, 30 * attempt), token);
            }
        }
    }

    private const int MaximumAttempts = 8;

    /// <summary>
    /// A stale invoice, a number or a period taken in the meantime, or a deadlock (EF Core wraps that one once more). Any other
    /// database error is not a conflict.
    /// </summary>
    private static bool IsConflict(Exception exception) => exception is DbUpdateConcurrencyException ||
        exception.GetBaseException() is SqlException sql &&
        (sql.Number == 1205 || sql.Number is 2601 or 2627 &&
            (sql.Message.Contains(InvoiceConfiguration.NumberIndex, StringComparison.Ordinal) ||
             sql.Message.Contains(InvoiceConfiguration.PeriodIndex, StringComparison.Ordinal)));

    public async Task<int> NextInvoiceSequenceAsync(Guid coachId, int year, CancellationToken token) =>
        await db.Set<Invoice>().IgnoreQueryFilters().CountAsync(x => x.CoachId == coachId && x.IssuedAt.Year == year, token) + 1;
}
