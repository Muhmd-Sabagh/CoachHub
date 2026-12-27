using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoachHub.Infrastructure.Media;

/// <summary>
/// Whether the space for uploaded files runs low, for the readiness probe. A shared host may not let the app see its
/// own quota, only the whole disk, so <c>Media:CapacityGigabytes</c> names the size of the plan and the files are counted
/// against it.
/// </summary>
public sealed class MediaSpace(MediaFolder folder, IOptions<MediaStorageOptions> options, TimeProvider timeProvider, ILogger<MediaSpace> logger)
{
    private const long Gigabyte = 1024L * 1024 * 1024;
    private const double LowFrom = 0.9;
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private readonly Lock _gate = new();
    private DateTimeOffset _nextCheck = DateTimeOffset.MinValue;
    private volatile bool _low;

    /// <summary>
    /// The last answer. It never waits: when an hour has passed, a new count starts in the background and the next
    /// probe reads it.
    /// </summary>
    public bool IsLow
    {
        get
        {
            lock (_gate)
            {
                if (timeProvider.GetUtcNow() < _nextCheck) return _low;
                _nextCheck = timeProvider.GetUtcNow() + Interval;
            }
            _ = Task.Run(() => Check());
            return _low;
        }
    }

    public bool Check()
    {
        try
        {
            var used = new DirectoryInfo(folder.Root).EnumerateFiles("*", SearchOption.AllDirectories).Sum(Length);
            var free = FreeOnDisk();
            var capacity = options.Value.CapacityGigabytes * Gigabyte;
            _low = free < Gigabyte || (capacity > 0 && used > capacity * LowFrom);
            if (_low)
                logger.LogWarning("Space for uploaded files runs low: {UsedMegabytes} MB used, {FreeMegabytes} MB free on the disk, plan of {Capacity} GB (0: not set).",
                    used / 1024 / 1024, free / 1024 / 1024, options.Value.CapacityGigabytes);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "The space used by uploaded files could not be measured.");
        }
        return _low;
    }

    // A file may be deleted while the folder is counted.
    private static long Length(FileInfo file)
    {
        try { return file.Length; }
        catch (FileNotFoundException) { return 0; }
    }

    private long FreeOnDisk()
    {
        try { return new DriveInfo(folder.Root).AvailableFreeSpace; }
        // Not every host lets an app ask, and a network path has no drive letter.
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException) { return long.MaxValue; }
    }
}
