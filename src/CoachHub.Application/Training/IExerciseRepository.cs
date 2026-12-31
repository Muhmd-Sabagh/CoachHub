using CoachHub.Application.Common.Models;
using CoachHub.Domain.ReferenceData;
using CoachHub.Domain.Training;

namespace CoachHub.Application.Training;

public interface IExerciseRepository
{
    Task<PagedResult<Exercise>> ListAsync(ExerciseQuery query, CancellationToken cancellationToken);
    /// <summary>The stored exercise, for changing it. A default exercise comes without the caller's changes.</summary>
    Task<Exercise?> FindAsync(Guid id, CancellationToken cancellationToken);
    /// <summary>The exercise as the caller sees it: a default exercise with the coach's changes (P28).</summary>
    Task<Exercise?> FindSeenAsync(Guid id, CancellationToken cancellationToken);
    /// <summary>The signed-in coach's changes to a default exercise, for changing them.</summary>
    Task<ExerciseChange?> FindChangeAsync(Guid exerciseId, CancellationToken cancellationToken);
    /// <summary>Saves the coach's changes: <paramref name="wanted"/> replaces <paramref name="existing"/>; null removes them.</summary>
    Task SaveChangeAsync(ExerciseChange? existing, ExerciseChange? wanted, CancellationToken cancellationToken);
    Task AddAsync(Exercise exercise, CancellationToken cancellationToken);
    Task SaveChangesAsync(CancellationToken cancellationToken);
    Task DeleteAsync(Exercise exercise, CancellationToken cancellationToken);
    Task<LegacyExerciseImportRecord?> FindLegacyImportAsync(int legacyId, CancellationToken cancellationToken);
    Task<ExerciseCategory> GetOrCreateCategoryAsync(string name, CancellationToken cancellationToken);
    /// <summary>The platform muscle group with this English name, if any.</summary>
    Task<Guid?> FindMuscleGroupIdAsync(string name, CancellationToken cancellationToken);
    Task AddImportedAsync(
        Exercise exercise,
        LegacyExerciseImportRecord importRecord,
        CancellationToken cancellationToken);
}