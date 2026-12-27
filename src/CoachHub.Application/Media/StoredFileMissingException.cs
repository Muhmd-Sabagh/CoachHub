namespace CoachHub.Application.Media;

/// <summary>
/// The record of a file exists, but the storage has no such file, for example after the database was restored without
/// its files. People are told the file is gone (404); the log keeps the storage key for whoever has to restore it.
/// </summary>
public sealed class StoredFileMissingException(string storageKey, Exception? innerException = null)
    : Exception($"The storage has no file '{storageKey}'.", innerException);
