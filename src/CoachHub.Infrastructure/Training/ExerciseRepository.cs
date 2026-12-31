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
        // The caller's version of a default exercise decides what is found and in which order (P28).
        var coachId = dbContext.TenantCoachId;
        var exercises =
            from exercise in dbContext.Set<Exercise>().AsNoTracking()
            join value in dbContext.Set<ExerciseChange>().Where(value => value.CoachId == coachId)
                on exercise.Id equals value.ExerciseId into changes
            from change in changes.DefaultIfEmpty()
            select new SeenExercise
            {
                Exercise = exercise,
                IsChanged = change != null,
                NameEn = change!.NameEn ?? exercise.NameEn,
                NameAr = change != null && (change.Changed & ExerciseFields.NameAr) != 0 ? change.NameAr : exercise.NameAr,
                YouTubeUrl = change != null && (change.Changed & ExerciseFields.YouTubeUrl) != 0 ? change.YouTubeUrl : exercise.YouTubeUrl,
                CategoryId = change!.ExerciseCategoryId ?? exercise.ExerciseCategoryId,
                IsActive = change!.IsActive ?? exercise.IsActive,
                Difficulty = change != null && (change.Changed & ExerciseFields.Difficulty) != 0 ? change.Difficulty : exercise.Difficulty,
                PrimaryMuscleGroupId = change != null && (change.Changed & ExerciseFields.PrimaryMuscle) != 0
                    ? change.PrimaryMuscleGroupId : exercise.PrimaryMuscleGroupId,
                OwnMuscles = change != null && (change.Changed & ExerciseFields.SecondaryMuscles) != 0,
                OwnEquipment = change != null && (change.Changed & ExerciseFields.Equipment) != 0,
                ChangeId = (Guid?)change!.Id
            };
        if (!string.IsNullOrWhiteSpace(query.SearchTerm))
        {
            var term = SearchText.Fold(query.SearchTerm);
            exercises = exercises.Where(row =>
                SearchText.Fold(row.NameEn).Contains(term) ||
                (row.NameAr != null && SearchText.Fold(row.NameAr).Contains(term)) ||
                (row.YouTubeUrl != null && row.YouTubeUrl.Contains(query.SearchTerm)));
        }
        // The query filter already limits custom exercises to the caller's coach.
        exercises = query.Scope switch
        {
            ExerciseScope.Platform => exercises.Where(row => row.Exercise.CoachId == null),
            ExerciseScope.Custom => exercises.Where(row => row.Exercise.CoachId != null),
            ExerciseScope.Changed => exercises.Where(row => row.IsChanged),
            _ => exercises
        };
        if (query.MuscleGroupId is { } muscle)
            exercises = exercises.Where(row => row.PrimaryMuscleGroupId == muscle ||
                (row.OwnMuscles
                    ? dbContext.Set<ExerciseChangeMuscle>().Any(link => link.ExerciseChangeId == row.ChangeId && link.MuscleGroupId == muscle)
                    : row.Exercise.SecondaryMuscles.Any(link => link.MuscleGroupId == muscle)));
        if (query.EquipmentId is { } equipment)
            exercises = exercises.Where(row => row.OwnEquipment
                ? dbContext.Set<ExerciseChangeEquipment>().Any(link => link.ExerciseChangeId == row.ChangeId && link.EquipmentId == equipment)
                : row.Exercise.Equipment.Any(link => link.EquipmentId == equipment));
        if (query.Difficulty is { } difficulty)
            exercises = exercises.Where(row => row.Difficulty == difficulty);
        if (query.CategoryId.HasValue)
            exercises = exercises.Where(row => row.CategoryId == query.CategoryId.Value);
        if (query.IsActive.HasValue)
            exercises = exercises.Where(row => row.IsActive == query.IsActive.Value);

        IOrderedQueryable<SeenExercise> sorted = query.SortBy == "active"
            ? (query.SortDescending ? exercises.OrderByDescending(row => row.IsActive) : exercises.OrderBy(row => row.IsActive))
            : (query.SortDescending ? exercises.OrderByDescending(row => row.NameEn) : exercises.OrderBy(row => row.NameEn));
        var total = await exercises.LongCountAsync(cancellationToken);
        var page = await sorted.ThenBy(row => row.Exercise.Id)
            .Skip((query.PageNumber - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(row => row.Exercise)
            .ToArrayAsync(cancellationToken);
        return new PagedResult<Exercise>(
            await dbContext.AsSeenAsync(page, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    public Task<Exercise?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<Exercise>().SingleOrDefaultAsync(exercise => exercise.Id == id, cancellationToken);

    public async Task<Exercise?> FindSeenAsync(Guid id, CancellationToken cancellationToken)
    {
        var exercise = await dbContext.Set<Exercise>().AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        return exercise is null ? null : (await dbContext.AsSeenAsync([exercise], cancellationToken))[0];
    }

    public Task<ExerciseChange?> FindChangeAsync(Guid exerciseId, CancellationToken cancellationToken) =>
        dbContext.Set<ExerciseChange>().SingleOrDefaultAsync(change => change.ExerciseId == exerciseId, cancellationToken);

    public Task SaveChangeAsync(ExerciseChange? existing, ExerciseChange? wanted, CancellationToken cancellationToken)
    {
        if (wanted is null && existing is not null) dbContext.Remove(existing);
        else if (wanted is not null && existing is null) dbContext.Add(wanted);
        return SaveChangesAsync(cancellationToken);
    }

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
            throw new ConflictException("The exercise is used by workout plans or workout logs, or was changed by a coach. Deactivate it instead.");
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

    /// <summary>An exercise with the values the caller sees, for filtering and sorting.</summary>
    private sealed class SeenExercise
    {
        public required Exercise Exercise { get; init; }
        public bool IsChanged { get; init; }
        public required string NameEn { get; init; }
        public string? NameAr { get; init; }
        public string? YouTubeUrl { get; init; }
        public Guid CategoryId { get; init; }
        public bool IsActive { get; init; }
        public ExerciseDifficulty? Difficulty { get; init; }
        public Guid? PrimaryMuscleGroupId { get; init; }
        public bool OwnMuscles { get; init; }
        public bool OwnEquipment { get; init; }
        public Guid? ChangeId { get; init; }
    }
}
