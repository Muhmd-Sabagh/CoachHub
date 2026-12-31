using CoachHub.Domain.Nutrition;
using CoachHub.Domain.Training;
using Microsoft.EntityFrameworkCore;

namespace CoachHub.Infrastructure.Persistence;

/// <summary>
/// Default foods and exercises as the signed-in coach and their clients see them (D8, P28). Every read that shows or
/// calculates with a catalog entry goes through here, so a coach's change counts everywhere. An administrator and
/// system work have no coach and get the entries as they are.
/// </summary>
internal static class CoachCatalog
{
    public static async Task<IReadOnlyList<FoodItem>> AsSeenAsync(
        this CoachHubDbContext dbContext, IReadOnlyCollection<FoodItem> foods, CancellationToken cancellationToken)
    {
        var coachId = dbContext.TenantCoachId;
        var ids = foods.Where(food => food.IsPlatform).Select(food => food.Id).ToArray();
        var changes = ids.Length == 0 || coachId == Guid.Empty
            ? []
            : await dbContext.Set<FoodItemChange>().AsNoTracking()
                .Where(change => change.CoachId == coachId && ids.Contains(change.FoodItemId))
                .ToDictionaryAsync(change => change.FoodItemId, cancellationToken);
        return foods.Select(food => food.AsSeenBy(coachId, changes.GetValueOrDefault(food.Id))).ToArray();
    }

    public static async Task<IReadOnlyList<Exercise>> AsSeenAsync(
        this CoachHubDbContext dbContext, IReadOnlyCollection<Exercise> exercises, CancellationToken cancellationToken)
    {
        var coachId = dbContext.TenantCoachId;
        var ids = exercises.Where(exercise => exercise.IsPlatform).Select(exercise => exercise.Id).ToArray();
        if (ids.Length == 0 || coachId == Guid.Empty) return exercises.ToArray();
        var changes = await dbContext.Set<ExerciseChange>().AsNoTracking()
            .Where(change => change.CoachId == coachId && ids.Contains(change.ExerciseId))
            .ToDictionaryAsync(change => change.ExerciseId, cancellationToken);
        return exercises.Select(exercise => changes.TryGetValue(exercise.Id, out var change) ? exercise.With(change) : exercise).ToArray();
    }
}
