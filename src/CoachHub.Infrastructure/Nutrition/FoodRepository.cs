using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Models;
using CoachHub.Application.Nutrition;
using CoachHub.Domain.Nutrition;
using CoachHub.Domain.ReferenceData;
using CoachHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoachHub.Infrastructure.Nutrition;

public sealed class FoodRepository(CoachHubDbContext dbContext) : IFoodRepository
{
    public async Task<PagedResult<FoodItem>> ListAsync(
        FoodQuery query,
        CancellationToken cancellationToken)
    {
        // The caller's version of a default food decides what is found and in which order (P28).
        var coachId = dbContext.TenantCoachId;
        var foods =
            from food in dbContext.Set<FoodItem>().AsNoTracking()
            join value in dbContext.Set<FoodItemChange>().Where(value => value.CoachId == coachId)
                on food.Id equals value.FoodItemId into changes
            from change in changes.DefaultIfEmpty()
            select new SeenFood
            {
                Food = food,
                IsChanged = change != null,
                NameEn = change!.NameEn ?? food.NameEn,
                NameAr = change != null && (change.Changed & FoodFields.NameAr) != 0 ? change.NameAr : food.NameAr,
                PieceNameEn = change != null && (change.Changed & FoodFields.Nutrition) != 0 ? change.PieceNameEn : food.PieceNameEn,
                PieceNameAr = change != null && (change.Changed & FoodFields.Nutrition) != 0 ? change.PieceNameAr : food.PieceNameAr,
                CategoryId = change!.FoodCategoryId ?? food.FoodCategoryId,
                Calories = change!.CaloriesPer100 ?? food.CaloriesPer100,
                Protein = change!.ProteinPer100 ?? food.ProteinPer100,
                IsActive = change!.IsActive ?? food.IsActive
            };

        if (!string.IsNullOrWhiteSpace(query.SearchTerm))
        {
            var term = SearchText.Fold(query.SearchTerm);
            foods = foods.Where(row =>
                SearchText.Fold(row.NameEn).Contains(term) ||
                (row.NameAr != null && SearchText.Fold(row.NameAr).Contains(term)) ||
                (row.PieceNameEn != null && SearchText.Fold(row.PieceNameEn).Contains(term)) ||
                (row.PieceNameAr != null && SearchText.Fold(row.PieceNameAr).Contains(term)));
        }
        // The query filter already limits custom foods to the caller's coach.
        foods = query.Scope switch
        {
            FoodScope.Platform => foods.Where(row => row.Food.CoachId == null),
            FoodScope.Custom => foods.Where(row => row.Food.CoachId != null),
            FoodScope.Changed => foods.Where(row => row.IsChanged),
            _ => foods
        };
        if (query.CategoryId.HasValue)
        {
            foods = foods.Where(row => row.CategoryId == query.CategoryId.Value);
        }
        if (query.IsActive.HasValue)
        {
            foods = foods.Where(row => row.IsActive == query.IsActive.Value);
        }

        var total = await foods.LongCountAsync(cancellationToken);
        var page = await ApplySort(foods, query.SortBy, query.SortDescending)
            .Skip((query.PageNumber - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(row => row.Food)
            .ToArrayAsync(cancellationToken);

        return new PagedResult<FoodItem>(
            await dbContext.AsSeenAsync(page, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    public Task<FoodItem?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<FoodItem>().SingleOrDefaultAsync(food => food.Id == id, cancellationToken);

    public async Task<FoodItem?> FindSeenAsync(Guid id, CancellationToken cancellationToken)
    {
        var food = await dbContext.Set<FoodItem>().AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        return food is null ? null : (await dbContext.AsSeenAsync([food], cancellationToken))[0];
    }

    public Task<FoodItemChange?> FindChangeAsync(Guid foodItemId, CancellationToken cancellationToken) =>
        dbContext.Set<FoodItemChange>().SingleOrDefaultAsync(change => change.FoodItemId == foodItemId, cancellationToken);

    // Deliberately cross-tenant: a standalone read that answers only yes or no (D8).
    public Task<bool> IsChangedByACoachAsync(Guid foodItemId, CancellationToken cancellationToken) =>
        dbContext.Set<FoodItemChange>().IgnoreQueryFilters().AnyAsync(change => change.FoodItemId == foodItemId, cancellationToken);

    public Task SaveChangeAsync(FoodItemChange? existing, FoodItemChange? wanted, CancellationToken cancellationToken)
    {
        if (wanted is null && existing is not null) dbContext.Remove(existing);
        else if (wanted is not null && existing is null) dbContext.Add(wanted);
        return SaveChangesAsync(cancellationToken);
    }

    public async Task AddAsync(FoodItem food, CancellationToken cancellationToken)
    {
        dbContext.Set<FoodItem>().Add(food);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            throw new ConflictException("A removed unit is used by a plan or was changed by a coach. Keep the unit.");
        }
    }

    public async Task DeleteAsync(FoodItem food, CancellationToken cancellationToken)
    {
        dbContext.Set<FoodItem>().Remove(food);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            throw new ConflictException("The food is used by plans, client profiles or food diaries, or was changed by a coach. Deactivate it instead.");
        }
    }

    public Task<LegacyFoodImportRecord?> FindLegacyImportAsync(
        int legacyId,
        CancellationToken cancellationToken) =>
        dbContext.Set<LegacyFoodImportRecord>()
            .AsNoTracking()
            .SingleOrDefaultAsync(record => record.LegacyId == legacyId, cancellationToken);

    public async Task<FoodCategory> GetOrCreateCategoryAsync(
        string categoryName,
        CancellationToken cancellationToken)
    {
        categoryName = string.IsNullOrWhiteSpace(categoryName) ? "Uncategorized" : categoryName.Trim();
        var category = await dbContext.Set<FoodCategory>()
            .SingleOrDefaultAsync(item => item.NameEn == categoryName, cancellationToken);
        if (category is not null)
        {
            return category;
        }

        category = FoodCategory.Create(categoryName, null, true);
        dbContext.Set<FoodCategory>().Add(category);
        await dbContext.SaveChangesAsync(cancellationToken);
        return category;
    }

    public async Task AddImportedAsync(
        FoodItem food,
        LegacyFoodImportRecord importRecord,
        CancellationToken cancellationToken)
    {
        dbContext.Set<FoodItem>().Add(food);
        dbContext.Set<LegacyFoodImportRecord>().Add(importRecord);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static IQueryable<SeenFood> ApplySort(IQueryable<SeenFood> foods, string? sortBy, bool descending)
    {
        IOrderedQueryable<SeenFood> sorted = sortBy switch
        {
            "calories" => descending ? foods.OrderByDescending(row => row.Calories) : foods.OrderBy(row => row.Calories),
            "protein" => descending ? foods.OrderByDescending(row => row.Protein) : foods.OrderBy(row => row.Protein),
            "active" => descending ? foods.OrderByDescending(row => row.IsActive) : foods.OrderBy(row => row.IsActive),
            _ => descending ? foods.OrderByDescending(row => row.NameEn) : foods.OrderBy(row => row.NameEn)
        };

        return sorted.ThenBy(row => row.Food.Id);
    }

    /// <summary>A food with the values the caller sees, for filtering and sorting.</summary>
    private sealed class SeenFood
    {
        public required FoodItem Food { get; init; }
        public bool IsChanged { get; init; }
        public required string NameEn { get; init; }
        public string? NameAr { get; init; }
        public string? PieceNameEn { get; init; }
        public string? PieceNameAr { get; init; }
        public Guid CategoryId { get; init; }
        public decimal Calories { get; init; }
        public decimal Protein { get; init; }
        public bool IsActive { get; init; }
    }
}
