namespace ServicesChecker.Infrastructure.Operations;

/// <summary>Enumeration and removal of the directory trees of packages and backups. Links are never followed.</summary>
internal static class DirectoryTree
{
    private const int DeleteAttempts = 3;

    public static readonly EnumerationOptions AllFiles = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = false,
        AttributesToSkip = FileAttributes.ReparsePoint,
        MatchType = MatchType.Simple
    };

    /// <summary>
    /// Deletes a directory with its content, retrying after clearing read-only attributes. A missing directory
    /// counts as deleted.
    /// </summary>
    public static bool TryDelete(string path, out string? error)
    {
        error = null;
        for (var attempt = 0; attempt < DeleteAttempts; attempt++)
        {
            try
            {
                if (!Directory.Exists(path))
                    return true;
                if (attempt > 0)
                    ClearReadOnly(path);
                Directory.Delete(path, recursive: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                error = ex.Message;
                Thread.Sleep(50 * (attempt + 1));
            }
        }

        return false;
    }

    private static void ClearReadOnly(string path)
    {
        foreach (var file in Directory.EnumerateFiles(path, "*", AllFiles))
        {
            var attributes = File.GetAttributes(file);
            if ((attributes & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
        }
    }
}
