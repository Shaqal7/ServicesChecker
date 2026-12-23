using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Application.Interfaces.Services;

/// <summary>
/// Manages Docker containers - list, start, stop, switch.
/// </summary>
public interface IDockerContainerManager
{
    /// <summary>Checks the <c>docker</c> command and the daemon; starts no process when the command is missing.</summary>
    Task<DockerAvailability> GetAvailabilityAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ContainerInfo>> GetContainersAsync(CancellationToken cancellationToken = default);
    Task StartContainerAsync(string containerId, CancellationToken cancellationToken = default);
    Task StopContainerAsync(string containerId, CancellationToken cancellationToken = default);
    Task SwitchContainerAsync(string? currentContainerId, string newContainerId, CancellationToken cancellationToken = default);
}
