using System.Text.Json.Serialization;
using CoachHub.Application.Calendar;
using CoachHub.Domain.Habits;

namespace CoachHub.Application.Habits;

/// <summary>
/// A habit as the coach fills it in. <c>Kind</c> and <c>StartsOn</c> (today by default) are fixed once it exists; the
/// target and weekdays count from the day they change.
/// </summary>
public sealed record HabitInput(
    HabitKind Kind, string Name, string? Notes, string? Unit, decimal? Target,
    [property: JsonConverter(typeof(DayOfWeekListConverter))] IReadOnlyList<DayOfWeek> Weekdays,
    DateOnly? StartsOn = null, DateOnly? EndsOn = null);

/// <summary>What the client did on a day: 1 for a check-off, otherwise the amount; null clears the day.</summary>
public sealed record HabitDayInput(decimal? Value);

/// <summary>A habit with its terms of today (or of its first or last day) and its progress.</summary>
public sealed record HabitResponse(
    Guid Id, HabitKind Kind, string Name, string? Notes, string? Unit, decimal Target,
    [property: JsonConverter(typeof(DayOfWeekListConverter))] IReadOnlyList<DayOfWeek> Weekdays,
    DateOnly StartsOn, DateOnly? EndsOn, bool HasEnded, bool IsTracked, HabitProgress Progress);
