namespace ServicesChecker.Infrastructure.Operations;

/// <summary>
/// A lock file opened with <see cref="FileShare.None"/>. Any other open of the same file fails, in this
/// process and in others; the operating system closes the handle when the process dies, so a crashed
/// operation never leaves a stale lock. Lock files are never deleted (deleting would race with an open).
/// </summary>
internal static class LockFile
{
    private const int ErrorSharingViolation = 32;
    private const int ErrorLockViolation = 33;

    /// <summary>Whether <paramref name="exception"/> means another handle has the file open.</summary>
    public static bool IsSharingViolation(IOException exception) =>
        (exception.HResult & 0xFFFF) is ErrorSharingViolation or ErrorLockViolation;

    /// <summary>
    /// Opens the lock file exclusively. Returns null when another handle holds it; any other failure
    /// (no access, invalid directory) is thrown.
    /// </summary>
    public static FileStream? TryOpen(string path)
    {
        try
        {
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, bufferSize: 1);
        }
        catch (IOException ex) when (IsSharingViolation(ex))
        {
            return null;
        }
    }
}
