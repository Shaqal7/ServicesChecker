namespace ServicesChecker.Domain.Enums;

/// <summary>Status of a deployment backup recorded in <c>deploy-state.json</c>.</summary>
public enum BackupStatus
{
    /// <summary>
    /// Registered before the first write to the installation and kept after a failed rollback:
    /// the installation may be half-updated, so the next deployment must be preceded by a restore.
    /// </summary>
    Pending,

    /// <summary>The installation matches the new package; the backup describes the previous one.</summary>
    Complete
}
