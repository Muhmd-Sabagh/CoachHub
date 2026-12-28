namespace CoachHub.Application.Common.Models;

/// <summary>
/// The calendar days services work with. The day where the reader is starts hours before or after the UTC day, so
/// what people read and the day a record starts by default follow the reader's day (<see cref="TimeProvider.LocalTimeZone"/>,
/// which the API takes from the request). Background work has no reader and uses the UTC day.
/// </summary>
public static class ReaderDay
{
    /// <summary>Today where the reader is.</summary>
    public static DateOnly Today(this TimeProvider time) => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    /// <summary>Today in UTC, for work without a reader and for limits on what may be written.</summary>
    public static DateOnly UtcToday(this TimeProvider time) => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
}
