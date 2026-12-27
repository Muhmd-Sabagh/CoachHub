using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoachHub.Infrastructure.Media;

/// <summary>
/// The folder that holds the files of the FileSystem provider. A relative <c>Media:StorageRoot</c> starts at the app's
/// content root, because a shared host may move a site to another absolute path (docs/deployment/MONSTERASP.md).
/// </summary>
public sealed class MediaFolder
{
    private const string TempVariable = "ASPNETCORE_TEMP";
    private static readonly TimeSpan AbandonedAfter = TimeSpan.FromDays(1);

    private readonly IHostEnvironment _environment;
    private readonly ILogger<MediaFolder> _logger;

    public MediaFolder(IOptions<MediaStorageOptions> options, IHostEnvironment environment, ILogger<MediaFolder> logger)
    {
        if (string.IsNullOrWhiteSpace(options.Value.StorageRoot))
            throw new InvalidOperationException("Media StorageRoot is required for FileSystem storage.");
        _environment = environment;
        _logger = logger;
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.Value.StorageRoot, environment.ContentRootPath));
        TempRoot = Path.Combine(Root, ".temp");
    }

    public string Root { get; }

    /// <summary>
    /// Unfinished files. It is inside <see cref="Root"/>, so a finished file moves to its place in one step, and a shared
    /// host asks for temporary files to stay inside the site.
    /// </summary>
    public string TempRoot { get; }

    /// <summary>
    /// Runs at start-up. Stops the app when the files would not be safe or could not be saved, instead of failing at the
    /// first upload.
    /// </summary>
    public void Prepare()
    {
        if (Deployed && IsInside(Root, _environment.ContentRootPath))
            throw new InvalidOperationException(
                "Media:StorageRoot is inside the app's own folder, which every deployment empties. " +
                "Choose a folder beside it, such as ../private/media.");
        try
        {
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(TempRoot);
            // Everything an upload needs: write, move and delete.
            var probe = Path.Combine(TempRoot, $"{Guid.NewGuid():N}.tmp");
            var moved = Path.Combine(Root, $".probe-{Guid.NewGuid():N}");
            File.WriteAllBytes(probe, [1]);
            File.Move(probe, moved);
            File.Delete(moved);
        }
        catch (Exception exception) when (DiskErrors.IsFull(exception))
        {
            // The rest of the app works without space for new files, so a full disk must not keep it down.
            _logger.LogError(exception, "There is no space left for uploaded files.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("The app cannot write to the folder in Media:StorageRoot.", exception);
        }
        DeleteAbandoned();
    }

    /// <summary>
    /// ASP.NET Core buffers uploads in the system's temporary folder unless this variable names another. It is read once,
    /// at the first upload, and holds for the whole process. A value the host sets wins.
    /// </summary>
    public void UseForUploadBuffers()
    {
        if (Deployed && string.IsNullOrEmpty(Environment.GetEnvironmentVariable(TempVariable)))
            Environment.SetEnvironmentVariable(TempVariable, TempRoot);
    }

    private bool Deployed => !_environment.IsDevelopment() && !_environment.IsEnvironment("Testing");

    private static bool IsInside(string path, string folder)
    {
        var relative = Path.GetRelativePath(folder, path);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>What a crash left behind. Only old files: another process of the site may still be writing recent ones.</summary>
    private void DeleteAbandoned()
    {
        try
        {
            foreach (var file in new DirectoryInfo(TempRoot).EnumerateFiles().Where(x => x.LastWriteTimeUtc < DateTime.UtcNow - AbandonedAfter))
                file.Delete();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "Old temporary files could not be deleted.");
        }
    }
}
