using System.Text.Json;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Infrastructure.Services;

public class DockerContainerManager : IDockerContainerManager
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(60);

    private readonly IDockerCommandRunner _docker;

    public DockerContainerManager(IDockerCommandRunner docker)
    {
        _docker = docker;
    }

    public async Task<DockerAvailability> GetAvailabilityAsync(CancellationToken cancellationToken = default)
    {
        if (!_docker.IsCommandAvailable())
            return DockerAvailability.NotInstalled;

        var result = await _docker.RunAsync("version --format \"{{.Server.Version}}\"", ProbeTimeout, cancellationToken);
        return result.ExitCode == 0 ? DockerAvailability.Running : DockerAvailability.NotRunning;
    }

    public async Task<IReadOnlyList<ContainerInfo>> GetContainersAsync(CancellationToken cancellationToken = default)
    {
        if (!_docker.IsCommandAvailable())
            return [];

        var result = await _docker.RunAsync("ps -a --format \"{{json .}}\"", CommandTimeout, cancellationToken);
        if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.Output))
            return [];

        var containers = new List<ContainerInfo>();
        foreach (var line in result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;

                var status = root.GetProperty("Status").GetString() ?? "";
                containers.Add(new ContainerInfo
                {
                    Id = root.GetProperty("ID").GetString() ?? "",
                    Name = root.GetProperty("Names").GetString() ?? "",
                    Image = root.GetProperty("Image").GetString() ?? "",
                    Status = status,
                    IsRunning = status.StartsWith("Up", StringComparison.OrdinalIgnoreCase)
                });
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                // Skip malformed lines
            }
        }

        return containers;
    }

    public async Task StartContainerAsync(string containerId, CancellationToken cancellationToken = default)
    {
        await RunAsync($"start {containerId}", cancellationToken);
    }

    public async Task StopContainerAsync(string containerId, CancellationToken cancellationToken = default)
    {
        await RunAsync($"stop {containerId}", cancellationToken);
    }

    public async Task SwitchContainerAsync(string? currentContainerId, string newContainerId, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrEmpty(currentContainerId) && currentContainerId != newContainerId)
        {
            await StopContainerAsync(currentContainerId, cancellationToken);
        }

        await StartContainerAsync(newContainerId, cancellationToken);
    }

    private async Task RunAsync(string arguments, CancellationToken cancellationToken)
    {
        if (!_docker.IsCommandAvailable())
            throw new InvalidOperationException("The docker command is not available on this machine.");

        await _docker.RunAsync(arguments, CommandTimeout, cancellationToken);
    }
}
