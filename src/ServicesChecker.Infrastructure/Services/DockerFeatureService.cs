using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Infrastructure.Services;

public sealed class DockerFeatureService : IDockerFeatureService
{
    private readonly ISettingsRepository _settings;
    private readonly IDockerContainerManager _containers;

    public DockerFeatureService(ISettingsRepository settings, IDockerContainerManager containers)
    {
        _settings = settings;
        _containers = containers;
    }

    public async Task<DockerFeatureState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        var mode = DockerMode.Auto;
        try
        {
            mode = (await _settings.GetAsync(cancellationToken)).DockerMode;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Unreadable settings: fall back to the default mode instead of hiding the whole screen.
        }

        if (mode == DockerMode.Disabled)
            return new DockerFeatureState(mode, false, null);

        var availability = await _containers.GetAvailabilityAsync(cancellationToken);
        var visible = mode == DockerMode.Enabled || availability != DockerAvailability.NotInstalled;
        return new DockerFeatureState(mode, visible, availability);
    }
}
