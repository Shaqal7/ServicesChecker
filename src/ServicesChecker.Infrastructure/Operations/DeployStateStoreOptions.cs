namespace ServicesChecker.Infrastructure.Operations;

/// <summary>Tuning for <see cref="JsonDeployStateStore"/>.</summary>
public sealed class DeployStateStoreOptions
{
    /// <summary>How long a read or update waits for another process to finish with the state file.</summary>
    public TimeSpan LockTimeout { get; init; } = TimeSpan.FromSeconds(5);
}
