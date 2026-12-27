namespace CoachHub.Application.Media;

public interface IMediaStorage
{
    Task<StoredMedia> StoreAsync(
        Stream content,
        string originalFileName,
        string contentType,
        CancellationToken cancellationToken);

    /// <summary>Throws <see cref="StoredFileMissingException"/> when the storage has no such file.</summary>
    Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken);

    Task DeleteAsync(string storageKey, CancellationToken cancellationToken);
}
