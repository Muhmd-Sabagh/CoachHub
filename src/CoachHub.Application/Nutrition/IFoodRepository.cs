using CoachHub.Application.Common.Models;
using CoachHub.Domain.Nutrition;
using CoachHub.Domain.ReferenceData;

namespace CoachHub.Application.Nutrition;

public interface IFoodRepository
{
    Task<PagedResult<FoodItem>> ListAsync(FoodQuery query, CancellationToken cancellationToken);
    /// <summary>The stored food, for changing it. A default food comes without the caller's changes.</summary>
    Task<FoodItem?> FindAsync(Guid id, CancellationToken cancellationToken);
    /// <summary>The food as the caller sees it: a default food with the coach's changes (P28).</summary>
    Task<FoodItem?> FindSeenAsync(Guid id, CancellationToken cancellationToken);
    /// <summary>The signed-in coach's changes to a default food, for changing them.</summary>
    Task<FoodItemChange?> FindChangeAsync(Guid foodItemId, CancellationToken cancellationToken);
    /// <summary>Whether any coach changed the food; no names or numbers.</summary>
    Task<bool> IsChangedByACoachAsync(Guid foodItemId, CancellationToken cancellationToken);
    /// <summary>Saves the coach's changes: <paramref name="wanted"/> replaces <paramref name="existing"/>; null removes them.</summary>
    Task SaveChangeAsync(FoodItemChange? existing, FoodItemChange? wanted, CancellationToken cancellationToken);
    Task AddAsync(FoodItem food, CancellationToken cancellationToken);
    Task SaveChangesAsync(CancellationToken cancellationToken);
    Task DeleteAsync(FoodItem food, CancellationToken cancellationToken);
    Task<LegacyFoodImportRecord?> FindLegacyImportAsync(int legacyId, CancellationToken cancellationToken);
    Task<FoodCategory> GetOrCreateCategoryAsync(string name, CancellationToken cancellationToken);
    Task AddImportedAsync(
        FoodItem food,
        LegacyFoodImportRecord importRecord,
        CancellationToken cancellationToken);
}