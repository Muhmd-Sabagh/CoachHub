using CoachHub.Application.Media;

namespace CoachHub.Infrastructure.Media;

public sealed class FileSystemMediaStorage(MediaFolder folder) : IMediaStorage
{
    private readonly string _storageRoot = folder.Root;

    public async Task<StoredMedia> StoreAsync(
        Stream content,
        string originalFileName,
        string contentType,
        CancellationToken cancellationToken)
    {
        var extension = ContentTypeExtension(contentType);
        var storageKey = Guid.NewGuid().ToString("N") + extension;
        var path = ResolveStoragePath(storageKey);

        // Written beside its place and then moved there, so a write that stops halfway never leaves a broken file.
        var unfinished = Path.Combine(folder.TempRoot, storageKey + ".tmp");
        try
        {
            Directory.CreateDirectory(folder.TempRoot);
            await using (var destination = new FileStream(
                unfinished,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true))
            {
                await content.CopyToAsync(destination, cancellationToken);
            }
            File.Move(unfinished, path);
        }
        catch (Exception exception)
        {
            DeleteUnfinished(unfinished);
            if (exception is IOException or UnauthorizedAccessException)
                throw new FileNotSavedException(DiskErrors.IsFull(exception), exception);
            throw;
        }
        return new StoredMedia(storageKey);
    }

    public Task<Stream> OpenReadAsync(
        string storageKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = ResolveStoragePath(storageKey);

        if (!File.Exists(path))
        {
            throw new StoredFileMissingException(storageKey);
        }

        Stream content = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            // Windows would otherwise refuse to delete a file while someone downloads it.
            FileShare.Read | FileShare.Delete,
            bufferSize: 81920,
            useAsync: true);

        return Task.FromResult(content);
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = ResolveStoragePath(storageKey);

        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    private string ResolveStoragePath(string storageKey)
    {
        if (Path.GetFileName(storageKey) != storageKey)
        {
            throw new InvalidOperationException("Invalid media storage key.");
        }

        var path = Path.GetFullPath(Path.Combine(_storageRoot, storageKey));
        var rootWithSeparator = _storageRoot.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        if (!path.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Media storage key escapes the configured root.");
        }

        return path;
    }

    private static void DeleteUnfinished(string path)
    {
        try { File.Delete(path); }
        // The first error matters more; start-up removes what stays behind (MediaFolder).
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private static string ContentTypeExtension(string contentType) => MediaFileExtensions.For(contentType);
}
