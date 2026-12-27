using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Models;
using CoachHub.Application.Training;
using CoachHub.Domain.ReferenceData;
using CoachHub.Domain.Training;
using CoachHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoachHub.Infrastructure.Training;

public sealed class ExerciseRepository(CoachHubDbContext dbContext) : IExerciseRepository
{
    public async Task<PagedResult<Exercise>> ListAsync(
        ExerciseQuery query,
        CancellationToken cancellationToken)
    {
        IQueryable<Exercise> exercises = dbContext.Set<Exercise>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.SearchTerm))
        {
            var term = SearchText.Fold(query.SearchTerm);
            exercises = exercises.Where(exercise =>
                SearchText.Fold(exercise.NameEn).Contains(term) ||
                (exercise.NameAr != null && SearchText.Fold(exercise.NameAr).Contains(term)) ||
                (exercise.YouTubeUrl != null && exercise.YouTubeUrl.Contains(query.SearchTerm)));
        }
        // The query filter already limits custom exercises to the caller's coach.
        if (query.Scope == ExerciseScope.Platform)
            exercises = exercises.Where(exercise => exercise.CoachId == null);
        else if (query.Scope == ExerciseScope.Custom)
            exercises = exercises.Where(exercise => exercise.CoachId != null);
        if (query.MuscleGroupId is { } muscle)
            exercises = exercises.Where(exercise => exercise.PrimaryMuscleGroupId == muscle ||
                exercise.SecondaryMuscles.Any(link => link.MuscleGroupId == muscle));
        if (query.EquipmentId is { } equipment)
            exercises = exercises.Where(exercise => exercise.Equipment.Any(link => link.EquipmentId == equipment));
        if (query.Difficulty is { } difficulty)
            exercises = exercises.Where(exercise => exercise.Difficulty == difficulty);
        if (query.CategoryId.HasValue)
        {
            exercises = exercises.Where(exercise =>
                exercise.ExerciseCategoryId == query.CategoryId.Value);
        }
        if (query.IsActive.HasValue)
        {
            exercises = exercises.Where(exercise => exercise.IsActive == query.IsActive.Value);
        }

        IOrderedQueryable<Exercise> sorted = query.SortBy == "active"
            ? (query.SortDescending
                ? exercises.OrderByDescending(exercise => exercise.IsActive)
                : exercises.OrderBy(exercise => exercise.IsActive))
            : (query.SortDescending
                ? exercises.OrderByDescending(exercise => exercise.NameEn)
                : exercises.OrderBy(exercise => exercise.NameEn));
        var ordered = sorted.ThenBy(exercise => exercise.Id);
        var total = await ordered.LongCountAsync(cancellationToken);
        var page = await ordered
            .Skip((query.PageNumber - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToArrayAsync(cancellationToken);
        return new PagedResult<Exercise>(page, query.PageNumber, query.PageSize, total);
    }

    public Task<Exercise?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<Exercise>().SingleOrDefaultAsync(exercise => exercise.Id == id, cancellationToken);

    public async Task AddAsync(Exercise exercise, CancellationToken cancellationToken)
    {
        dbContext.Set<Exercise>().Add(exercise);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken) =>
        dbContext.SaveChangesAsync(cancellationToken);

    public async Task DeleteAsync(Exercise exercise, CancellationToken cancellationToken)
    {
        dbContext.Set<Exercise>().Remove(exercise);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            throw new ConflictException("The exercise is used by workout plans or workout logs. Deactivate it instead.");
        }
    }

    public Task<LegacyExerciseImportRecord?> FindLegacyImportAsync(
        int legacyId,
        CancellationToken cancellationToken) =>
        dbContext.Set<LegacyExerciseImportRecord>()
            .AsNoTracking()
            .SingleOrDefaultAsync(record => record.LegacyId == legacyId, cancellationToken);

    public async Task<ExerciseCategory> GetOrCreateCategoryAsync(
        string categoryName,
        CancellationToken cancellationToken)
    {
        categoryName = string.IsNullOrWhiteSpace(categoryName) ? "Uncategorized" : categoryName.Trim();
        var category = await dbContext.Set<ExerciseCategory>()
            .SingleOrDefaultAsync(item => item.NameEn == categoryName, cancellationToken);
        if (category is not null) return category;
        category = ExerciseCategory.Create(categoryName, null, true);
        dbContext.Set<ExerciseCategory>().Add(category);
        await dbContext.SaveChangesAsync(cancellationToken);
        return category;
    }

    public async Task<Guid?> FindMuscleGroupIdAsync(string name, CancellationToken cancellationToken)
    {
        name = name.Trim();
        return await dbContext.Set<MuscleGroup>().Where(item => item.NameEn == name).Select(item => (Guid?)item.Id).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task AddImportedAsync(
        Exercise exercise,
        LegacyExerciseImportRecord importRecord,
        CancellationToken cancellationToken)
    {
        dbContext.Set<Exercise>().Add(exercise);
        dbContext.Set<LegacyExerciseImportRecord>().Add(importRecord);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}