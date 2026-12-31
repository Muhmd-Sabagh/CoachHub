using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Models;
using CoachHub.Application.ReferenceData;
using CoachHub.Domain.CoachPlans;
using CoachHub.Domain.Billing;
using CoachHub.Domain.Clients;
using CoachHub.Domain.Nutrition;
using CoachHub.Domain.ReferenceData;
using CoachHub.Domain.Training;
using CoachHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoachHub.Infrastructure.ReferenceData;

public sealed class ReferenceRepository<TEntity>(CoachHubDbContext dbContext)
    : IReferenceRepository<TEntity> where TEntity : ActiveReferenceEntity
{
    public async Task<PagedResult<TEntity>> ListAsync(
        ReferenceListQuery query,
        CancellationToken cancellationToken)
    {
        IQueryable<TEntity> items = dbContext.Set<TEntity>().AsNoTracking();

        if (query.IsActive.HasValue)
        {
            items = items.Where(item => item.IsActive == query.IsActive.Value);
        }

        items = ApplySearch(items, query.SearchTerm);
        items = ApplySort(items, query.SortBy, query.SortDescending);

        var total = await items.LongCountAsync(cancellationToken);
        var page = await items
            .Skip((query.PageNumber - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToArrayAsync(cancellationToken);

        return new PagedResult<TEntity>(page, query.PageNumber, query.PageSize, total);
    }

    public Task<TEntity?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<TEntity>().SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

    public Task<bool> KeyExistsAsync(
        string key,
        Guid? excludingId,
        Guid? coachId,
        CancellationToken cancellationToken)
    {
        var normalized = key.Trim().ToUpper();

        if (typeof(TEntity) == typeof(Package))
        {
            return dbContext.Set<Package>().IgnoreQueryFilters().AnyAsync(
                item => item.CoachId == coachId && item.NameEn.ToUpper() == normalized && (!excludingId.HasValue || item.Id != excludingId.Value),
                cancellationToken);
        }
        if (typeof(TEntity) == typeof(FoodCategory))
        {
            return dbContext.Set<FoodCategory>().AnyAsync(
                item => item.NameEn.ToUpper() == normalized && (!excludingId.HasValue || item.Id != excludingId.Value),
                cancellationToken);
        }
        if (typeof(TEntity) == typeof(ExerciseCategory))
        {
            return dbContext.Set<ExerciseCategory>().AnyAsync(
                item => item.NameEn.ToUpper() == normalized && (!excludingId.HasValue || item.Id != excludingId.Value),
                cancellationToken);
        }
        if (typeof(TEntity) == typeof(Equipment))
        {
            return dbContext.Set<Equipment>().AnyAsync(
                item => item.NameEn.ToUpper() == normalized && (!excludingId.HasValue || item.Id != excludingId.Value),
                cancellationToken);
        }
        if (typeof(TEntity) == typeof(MuscleGroup))
        {
            return dbContext.Set<MuscleGroup>().AnyAsync(
                item => item.NameEn.ToUpper() == normalized && (!excludingId.HasValue || item.Id != excludingId.Value),
                cancellationToken);
        }
        if (typeof(TEntity) == typeof(Currency))
        {
            return dbContext.Set<Currency>().AnyAsync(
                item => item.Code.ToUpper() == normalized && (!excludingId.HasValue || item.Id != excludingId.Value),
                cancellationToken);
        }
        if (typeof(TEntity) == typeof(PaymentAccount))
        {
            return dbContext.Set<PaymentAccount>().IgnoreQueryFilters().AnyAsync(
                item => item.CoachId == coachId && item.Name.ToUpper() == normalized && (!excludingId.HasValue || item.Id != excludingId.Value),
                cancellationToken);
        }

        throw UnsupportedType();
    }

    public async Task AddAsync(TEntity entity, CancellationToken cancellationToken)
    {
        dbContext.Set<TEntity>().Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken) =>
        dbContext.SaveChangesAsync(cancellationToken);

    public async Task DeleteAsync(TEntity entity, CancellationToken cancellationToken)
    {
        // Every coach's records count, and an administrator doesn't see them, so these checks deliberately read across
        // tenants (standalone queries that answer yes or no).
        if (entity is FoodCategory category &&
            (await dbContext.Set<FoodItem>().IgnoreQueryFilters()
                .AnyAsync(food => food.FoodCategoryId == category.Id, cancellationToken) ||
             await dbContext.Set<FoodItemChange>().IgnoreQueryFilters()
                .AnyAsync(change => change.FoodCategoryId == category.Id, cancellationToken)))
        {
            throw new ConflictException(
                "Food category cannot be deleted while food items reference it. Deactivate it instead.");
        }

        if (entity is ExerciseCategory exerciseCategory &&
            (await dbContext.Set<Exercise>().IgnoreQueryFilters()
                .AnyAsync(exercise => exercise.ExerciseCategoryId == exerciseCategory.Id, cancellationToken) ||
             await dbContext.Set<ExerciseChange>().IgnoreQueryFilters()
                .AnyAsync(change => change.ExerciseCategoryId == exerciseCategory.Id, cancellationToken)))
        {
            throw new ConflictException(
                "Exercise category cannot be deleted while exercises reference it. Deactivate it instead.");
        }
        if (entity is MuscleGroup muscle &&
            (await dbContext.Set<Exercise>().IgnoreQueryFilters()
                .AnyAsync(exercise => exercise.PrimaryMuscleGroupId == muscle.Id, cancellationToken) ||
             await dbContext.Set<ExerciseSecondaryMuscle>()
                .AnyAsync(link => link.MuscleGroupId == muscle.Id, cancellationToken) ||
             await dbContext.Set<ExerciseChange>().IgnoreQueryFilters()
                .AnyAsync(change => change.PrimaryMuscleGroupId == muscle.Id, cancellationToken) ||
             await dbContext.Set<ExerciseChangeMuscle>()
                .AnyAsync(link => link.MuscleGroupId == muscle.Id, cancellationToken)))
            throw new ConflictException("Muscle group is used by exercises. Deactivate it instead.");
        if (entity is Equipment equipment &&
            (await dbContext.Set<ExerciseEquipment>().AnyAsync(link => link.EquipmentId == equipment.Id, cancellationToken) ||
             await dbContext.Set<ExerciseChangeEquipment>().AnyAsync(link => link.EquipmentId == equipment.Id, cancellationToken)))
            throw new ConflictException("Equipment is used by exercises. Deactivate it instead.");
        if (entity is Package package && await dbContext.Set<Subscription>()
                .AnyAsync(subscription => subscription.PackageId == package.Id, cancellationToken))
            throw new ConflictException("Package is referenced by subscriptions. Deactivate it instead.");
        if (entity is Currency currency &&
            (await dbContext.Set<Subscription>().IgnoreQueryFilters()
                .AnyAsync(subscription => subscription.CurrencyId == currency.Id, cancellationToken) ||
             await dbContext.Set<SubscriptionRenewal>().IgnoreQueryFilters()
                .AnyAsync(renewal => renewal.CurrencyId == currency.Id, cancellationToken)))
            throw new ConflictException("Currency is referenced by subscriptions. Deactivate it instead.");
        if (entity is Currency used &&
            (await dbContext.Set<Package>().IgnoreQueryFilters()
                .AnyAsync(package => package.DefaultCurrencyId == used.Id, cancellationToken) ||
             await dbContext.Set<Invoice>().IgnoreQueryFilters()
                .AnyAsync(invoice => invoice.CurrencyId == used.Id, cancellationToken)))
            throw new ConflictException("Currency is used by packages or invoices. Deactivate it instead.");
        if (entity is Currency platform &&
            (await dbContext.Set<PlatformPlan>().AnyAsync(plan => plan.CurrencyId == platform.Id, cancellationToken) ||
             await dbContext.Set<CoachSubscription>().AnyAsync(plan => plan.CurrencyId == platform.Id, cancellationToken) ||
             await dbContext.Set<CoachPayment>().AnyAsync(payment => payment.CurrencyId == platform.Id, cancellationToken)))
            throw new ConflictException("Currency is used by coach plans or payments. Deactivate it instead.");
        if (entity is PaymentAccount account &&
            (await dbContext.Set<Subscription>()
                .AnyAsync(subscription => subscription.PaymentAccountId == account.Id, cancellationToken) ||
             await dbContext.Set<SubscriptionRenewal>()
                .AnyAsync(renewal => renewal.PaymentAccountId == account.Id, cancellationToken)))
            throw new ConflictException("Payment account is referenced by subscriptions. Deactivate it instead.");
        dbContext.Set<TEntity>().Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static IQueryable<TEntity> ApplySearch(IQueryable<TEntity> source, string? term)
    {
        if (string.IsNullOrWhiteSpace(term))
        {
            return source;
        }

        if (typeof(TEntity) == typeof(Package))
        {
            var typed = (IQueryable<Package>)(object)source;
            return (IQueryable<TEntity>)(object)typed.Where(item =>
                item.NameEn.Contains(term) ||
                (item.NameAr != null && item.NameAr.Contains(term)) ||
                (item.Description != null && item.Description.Contains(term)));
        }
        if (typeof(TEntity) == typeof(FoodCategory))
        {
            var typed = (IQueryable<FoodCategory>)(object)source;
            return (IQueryable<TEntity>)(object)typed.Where(item =>
                item.NameEn.Contains(term) || (item.NameAr != null && item.NameAr.Contains(term)));
        }
        if (typeof(TEntity) == typeof(ExerciseCategory))
        {
            var typed = (IQueryable<ExerciseCategory>)(object)source;
            return (IQueryable<TEntity>)(object)typed.Where(item =>
                item.NameEn.Contains(term) || (item.NameAr != null && item.NameAr.Contains(term)));
        }
        if (typeof(TEntity) == typeof(Equipment))
        {
            var typed = (IQueryable<Equipment>)(object)source;
            return (IQueryable<TEntity>)(object)typed.Where(item =>
                item.NameEn.Contains(term) || (item.NameAr != null && item.NameAr.Contains(term)));
        }
        if (typeof(TEntity) == typeof(MuscleGroup))
        {
            var typed = (IQueryable<MuscleGroup>)(object)source;
            return (IQueryable<TEntity>)(object)typed.Where(item =>
                item.NameEn.Contains(term) || (item.NameAr != null && item.NameAr.Contains(term)));
        }
        if (typeof(TEntity) == typeof(Currency))
        {
            var typed = (IQueryable<Currency>)(object)source;
            return (IQueryable<TEntity>)(object)typed.Where(item =>
                item.Code.Contains(term) || item.Name.Contains(term) ||
                (item.Symbol != null && item.Symbol.Contains(term)));
        }
        if (typeof(TEntity) == typeof(PaymentAccount))
        {
            var typed = (IQueryable<PaymentAccount>)(object)source;
            return (IQueryable<TEntity>)(object)typed.Where(item =>
                item.Name.Contains(term) || (item.Details != null && item.Details.Contains(term)));
        }

        throw UnsupportedType();
    }

    private static IQueryable<TEntity> ApplySort(
        IQueryable<TEntity> source,
        string? sortBy,
        bool descending)
    {
        if (sortBy == "active")
        {
            return descending
                ? source.OrderByDescending(item => item.IsActive).ThenBy(item => item.Id)
                : source.OrderBy(item => item.IsActive).ThenBy(item => item.Id);
        }

        if (typeof(TEntity) == typeof(Currency))
        {
            var typed = (IQueryable<Currency>)(object)source;
            var sorted = sortBy == "name"
                ? (descending ? typed.OrderByDescending(item => item.Name) : typed.OrderBy(item => item.Name))
                : (descending ? typed.OrderByDescending(item => item.Code) : typed.OrderBy(item => item.Code));
            return (IQueryable<TEntity>)(object)sorted.ThenBy(item => item.Id);
        }
        if (typeof(TEntity) == typeof(PaymentAccount))
        {
            var typed = (IQueryable<PaymentAccount>)(object)source;
            var sorted = descending ? typed.OrderByDescending(item => item.Name) : typed.OrderBy(item => item.Name);
            return (IQueryable<TEntity>)(object)sorted.ThenBy(item => item.Id);
        }
        if (typeof(TEntity) == typeof(Package))
        {
            var typed = (IQueryable<Package>)(object)source;
            var sorted = descending ? typed.OrderByDescending(item => item.NameEn) : typed.OrderBy(item => item.NameEn);
            return (IQueryable<TEntity>)(object)sorted.ThenBy(item => item.Id);
        }
        if (typeof(TEntity) == typeof(FoodCategory))
        {
            var typed = (IQueryable<FoodCategory>)(object)source;
            var sorted = descending ? typed.OrderByDescending(item => item.NameEn) : typed.OrderBy(item => item.NameEn);
            return (IQueryable<TEntity>)(object)sorted.ThenBy(item => item.Id);
        }
        if (typeof(TEntity) == typeof(ExerciseCategory))
        {
            var typed = (IQueryable<ExerciseCategory>)(object)source;
            var sorted = descending ? typed.OrderByDescending(item => item.NameEn) : typed.OrderBy(item => item.NameEn);
            return (IQueryable<TEntity>)(object)sorted.ThenBy(item => item.Id);
        }
        if (typeof(TEntity) == typeof(Equipment))
        {
            var typed = (IQueryable<Equipment>)(object)source;
            var sorted = descending ? typed.OrderByDescending(item => item.NameEn) : typed.OrderBy(item => item.NameEn);
            return (IQueryable<TEntity>)(object)sorted.ThenBy(item => item.Id);
        }
        if (typeof(TEntity) == typeof(MuscleGroup))
        {
            var typed = (IQueryable<MuscleGroup>)(object)source;
            var sorted = descending ? typed.OrderByDescending(item => item.NameEn) : typed.OrderBy(item => item.NameEn);
            return (IQueryable<TEntity>)(object)sorted.ThenBy(item => item.Id);
        }

        throw UnsupportedType();
    }

    private static InvalidOperationException UnsupportedType() =>
        new($"Unsupported reference entity type: {typeof(TEntity).Name}.");
}