namespace ServicesChecker.Infrastructure.Services;

/// <summary>Decides which running processes block a self-update of a given executable.</summary>
public static class UpdateProcessGuard
{
    /// <summary>
    /// Ids of the processes that run the executable at <paramref name="executablePath"/>, except <paramref name="ownProcessId"/>.
    /// A process with the same name whose path cannot be read counts as blocking: it may be an elevated copy of this very executable.
    /// </summary>
    public static IReadOnlyList<int> FindBlockingProcessIds(
        string executablePath,
        int ownProcessId,
        IEnumerable<RunningProcess> processes)
    {
        var expectedPath = Path.GetFullPath(executablePath);
        var expectedName = Path.GetFileNameWithoutExtension(expectedPath);

        return processes
            .Where(p => p.Id != ownProcessId)
            .Where(p => string.Equals(p.Name, expectedName, StringComparison.OrdinalIgnoreCase))
            .Where(p => p.ExecutablePath is null
                        || string.Equals(Path.GetFullPath(p.ExecutablePath), expectedPath, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Id)
            .Distinct()
            .Order()
            .ToArray();
    }
}
