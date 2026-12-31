using CoachHub.Application.CoachPlans;
using CoachHub.Domain.Clients;
using CoachHub.Domain.CoachPlans;
using CoachHub.Domain.Coaches;
using CoachHub.Domain.Media;
using CoachHub.Domain.ReferenceData;
using CoachHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoachHub.Infrastructure.CoachPlans;

public sealed class PlatformPlanConfiguration : IEntityTypeConfiguration<PlatformPlan>
{
    public void Configure(EntityTypeBuilder<PlatformPlan> builder)
    {
        builder.ToTable("PlatformPlans");
        builder.HasKey(x => x.Id);
        builder.Ignore(x => x.Terms);
        builder.Property(x => x.NameEn).HasMaxLength(PlatformPlan.MaximumNameLength).IsRequired();
        builder.Property(x => x.NameAr).HasMaxLength(PlatformPlan.MaximumNameLength);
        builder.Property(x => x.Price).HasPrecision(18, 2);
        builder.Property(x => x.StorageGigabytes).HasPrecision(9, 2);
        builder.HasIndex(x => x.NameEn).IsUnique();
        builder.HasOne<Currency>().WithMany().HasForeignKey(x => x.CurrencyId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CoachSubscriptionConfiguration : IEntityTypeConfiguration<CoachSubscription>
{
    public void Configure(EntityTypeBuilder<CoachSubscription> builder)
    {
        builder.ToTable("CoachSubscriptions");
        builder.HasKey(x => x.Id);
        // Payments move the end date, so the version stops two saved at once from adding their months twice or losing them.
        builder.Property<byte[]>("RowVersion").IsRowVersion();
        builder.Ignore(x => x.Terms);
        builder.Ignore(x => x.ReadOnlyFrom);
        builder.Property(x => x.PlanNameEn).HasMaxLength(PlatformPlan.MaximumNameLength).IsRequired();
        builder.Property(x => x.PlanNameAr).HasMaxLength(PlatformPlan.MaximumNameLength);
        builder.Property(x => x.Price).HasPrecision(18, 2);
        builder.Property(x => x.StorageGigabytes).HasPrecision(9, 2);
        builder.HasIndex(x => x.CoachId).IsUnique();
        builder.HasIndex(x => x.EndsOn);
        builder.HasOne<PlatformPlan>().WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Currency>().WithMany().HasForeignKey(x => x.CurrencyId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CoachPaymentConfiguration : IEntityTypeConfiguration<CoachPayment>
{
    public void Configure(EntityTypeBuilder<CoachPayment> builder)
    {
        builder.ToTable("CoachPayments");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.PlanNameEn).HasMaxLength(PlatformPlan.MaximumNameLength).IsRequired();
        builder.Property(x => x.PlanNameAr).HasMaxLength(PlatformPlan.MaximumNameLength);
        builder.Property(x => x.Amount).HasPrecision(18, 2);
        builder.Property(x => x.Reference).HasMaxLength(CoachPayment.MaximumReferenceLength);
        builder.Property(x => x.VoidReason).HasMaxLength(CoachPayment.MaximumReasonLength);
        builder.HasIndex(x => new { x.CoachId, x.PaidOn });
        builder.HasIndex(x => x.PaidOn);
        builder.HasOne<Currency>().WithMany().HasForeignKey(x => x.CurrencyId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CoachPlanRepository(CoachHubDbContext dbContext) : ICoachPlanRepository
{
    public async Task<IReadOnlyList<PlatformPlan>> ListPlansAsync(CancellationToken cancellationToken) =>
        await dbContext.Set<PlatformPlan>().AsNoTracking()
            .OrderByDescending(x => x.IsActive).ThenBy(x => x.Price).ThenBy(x => x.NameEn).ToArrayAsync(cancellationToken);

    public Task<PlatformPlan?> FindPlanAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<PlatformPlan>().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, int>> CoachesPerPlanAsync(CancellationToken cancellationToken) =>
        await dbContext.Set<CoachSubscription>().GroupBy(x => x.PlanId).Select(x => new { x.Key, Count = x.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

    public Task<bool> CoachExistsAsync(Guid coachId, CancellationToken cancellationToken) =>
        dbContext.Set<Coach>().AnyAsync(x => x.Id == coachId, cancellationToken);

    public Task<CoachSubscription?> FindSubscriptionAsync(Guid coachId, CancellationToken cancellationToken) =>
        dbContext.Set<CoachSubscription>().SingleOrDefaultAsync(x => x.CoachId == coachId, cancellationToken);

    public async Task<IReadOnlyList<CoachPayment>> ListPaymentsAsync(Guid coachId, CancellationToken cancellationToken) =>
        await dbContext.Set<CoachPayment>().Where(x => x.CoachId == coachId)
            .OrderByDescending(x => x.PaidOn).ThenByDescending(x => x.RecordedAt).ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, string>> CurrencyCodesAsync(CancellationToken cancellationToken) =>
        await dbContext.Set<Currency>().ToDictionaryAsync(x => x.Id, x => x.Code, cancellationToken);

    // The three reads below lift the tenant filters on purpose (P26): a client's request depends on their coach's plan,
    // which the client can't read, and the administrator sees totals of a coach's rows, never the rows. Each names one
    // coach, and only a standing or a total leaves it.
    public async Task<CoachStanding?> StandingAsync(Guid coachId, CancellationToken cancellationToken)
    {
        var coach = await dbContext.Set<Coach>().Where(x => x.Id == coachId).Select(x => new { x.IsActive }).SingleOrDefaultAsync(cancellationToken);
        if (coach is null) return null;
        var plan = await dbContext.Set<CoachSubscription>().IgnoreQueryFilters().Where(x => x.CoachId == coachId)
            .Select(x => new { x.EndsOn, x.IsTrial, x.MaxActiveClients, x.StorageGigabytes }).SingleOrDefaultAsync(cancellationToken);
        return new CoachStanding(coach.IsActive, plan?.EndsOn, plan?.IsTrial ?? false, plan?.MaxActiveClients, plan?.StorageGigabytes);
    }

    public Task<int> CountActiveClientsAsync(Guid coachId, CancellationToken cancellationToken) =>
        dbContext.Set<Client>().IgnoreQueryFilters().CountAsync(x => x.CoachId == coachId && x.IsActive, cancellationToken);

    public Task<long> SumStorageAsync(Guid coachId, CancellationToken cancellationToken) =>
        dbContext.Set<MediaAsset>().IgnoreQueryFilters().Where(x => x.CoachId == coachId).SumAsync(x => x.SizeBytes, cancellationToken);

    public void Add(PlatformPlan plan) => dbContext.Add(plan);
    public void Add(CoachSubscription subscription) => dbContext.Add(subscription);
    public void Add(CoachPayment payment) => dbContext.Add(payment);
    public Task SaveChangesAsync(CancellationToken cancellationToken) => dbContext.SaveChangesAsync(cancellationToken);
}

internal static class CoachPlanQueries
{
    /// <summary>The coaches with a status on a day; the SQL twin of <see cref="CoachSubscription.StatusOn"/>, keep them identical.</summary>
    public static IQueryable<Coach> WithPlanStatus(this IQueryable<Coach> coaches, CoachHubDbContext db, CoachPlanStatus status, DateOnly today)
    {
        var plans = db.Set<CoachSubscription>();
        var endedBy = today.AddDays(-CoachSubscription.GraceDays);
        return status switch
        {
            CoachPlanStatus.Suspended => coaches.Where(x => !x.IsActive),
            CoachPlanStatus.None => coaches.Where(x => x.IsActive && !plans.Any(p => p.CoachId == x.Id)),
            CoachPlanStatus.Ended => coaches.Where(x => x.IsActive && plans.Any(p => p.CoachId == x.Id && p.EndsOn <= endedBy)),
            CoachPlanStatus.PastDue => coaches.Where(x => x.IsActive && plans.Any(p => p.CoachId == x.Id && p.EndsOn > endedBy && p.EndsOn <= today)),
            CoachPlanStatus.Trial => coaches.Where(x => x.IsActive && plans.Any(p => p.CoachId == x.Id && p.EndsOn > today && p.IsTrial)),
            CoachPlanStatus.Active => coaches.Where(x => x.IsActive && plans.Any(p => p.CoachId == x.Id && p.EndsOn > today && !p.IsTrial)),
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
        };
    }
}
