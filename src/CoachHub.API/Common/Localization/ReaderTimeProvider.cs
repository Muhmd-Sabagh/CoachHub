using System.Globalization;

namespace CoachHub.API.Common.Localization;

/// <summary>
/// The system clock with the reader's time zone: the web app sends its offset from UTC in minutes with each request.
/// UTC applies without a (valid) offset and to work outside a request. Offsets that no place on Earth has are
/// ignored, so a caller can move "today" by a day at most.
/// </summary>
public class ReaderTimeProvider(IHttpContextAccessor accessor) : TimeProvider
{
    public const string Header = "X-Utc-Offset";
    private const int Earliest = -12 * 60;
    private const int Latest = 14 * 60;

    public override TimeZoneInfo LocalTimeZone => Zone(accessor.HttpContext?.Request.Headers[Header].ToString());

    internal static TimeZoneInfo Zone(string? offset) =>
        int.TryParse(offset, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var minutes) &&
        minutes is >= Earliest and <= Latest and not 0
            ? TimeZoneInfo.CreateCustomTimeZone("Reader", TimeSpan.FromMinutes(minutes), "Reader", "Reader")
            : TimeZoneInfo.Utc;
}
