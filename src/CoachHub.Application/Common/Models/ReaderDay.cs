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

    /// <summary>The day a moment falls on where the reader is.</summary>
    public static DateOnly DayOf(this TimeProvider time, DateTimeOffset moment) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, time.LocalTimeZone).DateTime);

    /// <summary>The moment <paramref name="day"/> starts where the reader is.</summary>
    public static DateTimeOffset StartOf(this TimeProvider time, DateOnly day)
    {
        var midnight = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(midnight, time.LocalTimeZone.GetUtcOffset(midnight));
    }

    /// <summary>Today in UTC, for work without a reader and for limits on what may be written.</summary>
    public static DateOnly UtcToday(this TimeProvider time) => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
}
