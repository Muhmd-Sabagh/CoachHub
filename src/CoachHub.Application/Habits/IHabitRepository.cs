using CoachHub.Domain.Habits;

namespace CoachHub.Application.Habits;

/// <summary>Habit reads under the tenant filters. Writes go through <c>IProgressRepository</c>, which shares the unit of work.</summary>
public interface IHabitRepository
{
    Task<IReadOnlyList<Habit>> ListAsync(Guid clientId, CancellationToken cancellationToken);
    /// <summary>One habit with its terms, tracked for changes.</summary>
    Task<Habit?> FindAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<HabitLog>> ListLogsAsync(Guid clientId, CancellationToken cancellationToken);
    Task<HabitLog?> FindLogAsync(Guid habitId, DateOnly date, CancellationToken cancellationToken);
    Task<bool> HasLogsAsync(Guid habitId, CancellationToken cancellationToken);
}
