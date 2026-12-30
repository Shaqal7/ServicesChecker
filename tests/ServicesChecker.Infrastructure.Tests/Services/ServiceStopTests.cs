using FluentAssertions;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Services;
using ServicesChecker.Infrastructure.Tests.TestSupport;

namespace ServicesChecker.Infrastructure.Tests.Services;

/// <summary>
/// Stopping a real service whose process still holds a file after Windows reports the service as stopped, as happens
/// with the files of an installation right before a deployment copies over them.
/// </summary>
public class ServiceStopTests : IDisposable
{
    private static readonly TimeSpan LongTimeout = TimeSpan.FromSeconds(60);
    private readonly TempAppDirectory _app = new();
    private readonly WindowsServiceManager _manager = new();

    public void Dispose() => _app.Dispose();

    [InstalledServiceFact]
    public async Task TryStopAsync_ProcessOutlivesTheService_WaitsUntilItsFilesAreFree()
    {
        using var service = await StartAsync(TimeSpan.FromSeconds(3));

        var result = await _manager.TryStopAsync(service.Name, LongTimeout);

        service.IsFileHeld.Should().BeFalse();
        result.Succeeded.Should().BeTrue(result.Message);
    }

    [InstalledServiceFact]
    public async Task TryStopAsync_AfterAStopThatDidNotWait_WaitsUntilTheFilesAreFree()
    {
        using var service = await StartAsync(TimeSpan.FromSeconds(3));
        await _manager.StopAsync(service.Name);

        var result = await _manager.TryStopAsync(service.Name, LongTimeout);

        service.IsFileHeld.Should().BeFalse();
        result.Succeeded.Should().BeTrue(result.Message);
    }

    [InstalledServiceFact]
    public async Task TryStopAsync_ProcessDoesNotEnd_TimesOutUntilItIsKilled()
    {
        using var service = await StartAsync(TimeSpan.FromMinutes(10));

        var first = await _manager.TryStopAsync(service.Name, TimeSpan.FromSeconds(5));
        var second = await _manager.TryStopAsync(service.Name, TimeSpan.FromSeconds(1));
        var status = await _manager.GetStatusAsync(service.Name);
        service.KillProcess();
        var third = await _manager.TryStopAsync(service.Name, LongTimeout);

        first.Outcome.Should().Be(ServiceControlOutcome.Timeout);
        second.Outcome.Should().Be(ServiceControlOutcome.Timeout, "the service is stopped, but its process still runs");
        status.Should().Be(ServiceStatus.Stopped);
        third.Succeeded.Should().BeTrue(third.Message);
    }

    [InstalledServiceFact]
    public async Task TryStopAsync_ServiceOfAnotherAccount_WaitsUntilItsFilesAreFree()
    {
        using var service = await StartAsync(TimeSpan.FromSeconds(3), asNetworkService: true);

        var result = await _manager.TryStopAsync(service.Name, LongTimeout);

        service.IsFileHeld.Should().BeFalse();
        result.Succeeded.Should().BeTrue(result.Message);
    }

    [InstalledServiceFact]
    public async Task TryStopAsync_DependentServiceIsStoppedToo_WaitsUntilItsFilesAreFree()
    {
        using var service = await StartAsync(TimeSpan.Zero);
        using var dependent = await StartAsync(TimeSpan.FromSeconds(3), dependsOn: service.Name);

        var result = await _manager.TryStopAsync(service.Name, LongTimeout);

        (await _manager.GetStatusAsync(dependent.Name)).Should().Be(ServiceStatus.Stopped);
        dependent.IsFileHeld.Should().BeFalse();
        result.Succeeded.Should().BeTrue(result.Message);
    }

    [InstalledServiceFact]
    public async Task TryStopAsync_StoppedEarlierAsADependentService_WaitsUntilItsFilesAreFree()
    {
        using var service = await StartAsync(TimeSpan.Zero);
        using var dependent = await StartAsync(TimeSpan.FromSeconds(3), dependsOn: service.Name);
        await _manager.StopAsync(service.Name);

        var result = await _manager.TryStopAsync(dependent.Name, LongTimeout);

        dependent.IsFileHeld.Should().BeFalse();
        result.Succeeded.Should().BeTrue(result.Message);
    }

    private async Task<InstalledTestService> StartAsync(TimeSpan linger, bool asNetworkService = false, string? dependsOn = null)
    {
        var service = new InstalledTestService(_app.Path, linger, asNetworkService, dependsOn);
        try
        {
            var started = await _manager.TryStartAsync(service.Name, LongTimeout);
            started.Succeeded.Should().BeTrue(started.Message);
            service.IsFileHeld.Should().BeTrue();
            return service;
        }
        catch
        {
            service.Dispose();
            throw;
        }
    }
}
