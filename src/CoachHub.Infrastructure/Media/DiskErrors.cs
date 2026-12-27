namespace CoachHub.Infrastructure.Media;

public static class DiskErrors
{
    /// <summary>
    /// Whether a write failed because the disk or the account's quota is full. .NET has no exception type for it, only
    /// the operating system's code: Windows ERROR_DISK_FULL, ERROR_HANDLE_DISK_FULL and ERROR_DISK_QUOTA_EXCEEDED, and
    /// Linux ENOSPC and EDQUOT.
    /// </summary>
    public static bool IsFull(Exception exception) => exception is IOException && exception.HResult is
        unchecked((int)0x80070070) or unchecked((int)0x80070027) or unchecked((int)0x8007050F) or 28 or 122;
}
