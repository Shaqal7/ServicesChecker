using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Application.Interfaces.Services;

/// <summary>
/// Decides, from the Docker mode in the settings and the machine, whether Docker items are shown.
/// </summary>
public interface IDockerFeatureService
{
    /// <summary>
    /// Reads the current mode. <c>Disabled</c> never touches Docker; <c>Auto</c> hides Docker items when the
    /// <c>docker</c> command is missing; <c>Enabled</c> always shows them. Reflects a changed mode without a restart.
    /// </summary>
    Task<DockerFeatureState> GetStateAsync(CancellationToken cancellationToken = default);
}

/// <param name="Mode">The configured mode.</param>
/// <param name="IsVisible">Whether Docker items (containers, Docker statistics) are shown.</param>
/// <param name="Availability">Null when the mode is <c>Disabled</c> (Docker was not asked).</param>
public sealed record DockerFeatureState(DockerMode Mode, bool IsVisible, DockerAvailability? Availability);
