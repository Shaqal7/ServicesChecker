namespace ServicesChecker.Domain.Enums;

/// <summary>Whether Docker can be used on this machine.</summary>
public enum DockerAvailability
{
    /// <summary>The <c>docker</c> command is not available.</summary>
    NotInstalled,

    /// <summary>The command exists but the Docker daemon does not answer.</summary>
    NotRunning,

    /// <summary>The daemon answers.</summary>
    Running
}
