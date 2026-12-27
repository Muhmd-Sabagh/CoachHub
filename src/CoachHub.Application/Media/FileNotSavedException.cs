namespace CoachHub.Application.Media;

/// <summary>
/// A file could not be written to the storage, and nothing of it was kept. <paramref name="storageFull"/> tells the one
/// cause where trying again does not help: there is no space left.
/// </summary>
public sealed class FileNotSavedException(bool storageFull, Exception innerException)
    : Exception(storageFull ? "The storage has no space left." : "The storage refused the file.", innerException)
{
    public bool StorageFull => storageFull;
}
