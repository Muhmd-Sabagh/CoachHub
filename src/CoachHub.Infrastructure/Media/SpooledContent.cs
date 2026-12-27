namespace CoachHub.Infrastructure.Media;

/// <summary>
/// Copies a stored file to where it can be read in any order (range requests need that) without keeping large ones in
/// memory: a 50 MB video opened by a few people at once would otherwise use up a small host. Files over
/// <see cref="MemoryLimit"/> go through a temporary file that disappears when the stream is closed.
/// </summary>
public static class SpooledContent
{
    public const int MemoryLimit = 1024 * 1024;

    /// <summary>Where ASP.NET Core buffers uploads too: a host may want temporary files inside the site.</summary>
    private static string TempFolder => Environment.GetEnvironmentVariable("ASPNETCORE_TEMP") is { Length: > 0 } folder ? folder : Path.GetTempPath();

    public static async Task<Stream> CopyAsync(Stream source, long? length, CancellationToken cancellationToken)
    {
        Stream copy = length is { } known && known <= MemoryLimit
            ? new MemoryStream((int)known)
            : new FileStream(Path.Combine(TempFolder, $"coachhub-{Guid.NewGuid():N}.tmp"), new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous | FileOptions.DeleteOnClose
            });
        try
        {
            await source.CopyToAsync(copy, cancellationToken);
            copy.Position = 0;
            return copy;
        }
        catch
        {
            await copy.DisposeAsync();
            throw;
        }
    }
}
