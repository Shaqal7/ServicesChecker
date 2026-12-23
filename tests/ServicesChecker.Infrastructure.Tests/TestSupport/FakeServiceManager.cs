using System.Collections.Concurrent;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Infrastructure.Tests.TestSupport;

/// <summary>
/// Windows services as a test double (creating real services needs administrator rights). Records every
/// stop and start as <c>stop:&lt;name&gt;</c> / <c>start:&lt;name&gt;</c> in call order.
/// </summary>
public sealed class FakeServiceManager : IWindowsServiceManager
{
    private readonly ConcurrentDictionary<string, FakeService> _services = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<string> _calls = new();

    public IReadOnlyList<string> Calls => _calls.ToList();

    public FakeService Add(string name, ServiceStatus status = ServiceStatus.Running)
    {
        var service = new FakeService { Status = status };
        _services[name] = service;
        return service;
    }

    public FakeService this[string name] => _services[name];

    public void ClearCalls() => _calls.Clear();

    public Task<ServiceControlResult> CheckControlAsync(string serviceName, CancellationToken cancellationToken = default) =>
        Task.FromResult(_services.TryGetValue(serviceName, out var service)
            ? service.Check
            : new ServiceControlResult(ServiceControlOutcome.NotFound, "the service does not exist"));

    public Task<ServiceControlResult> TryStopAsync(string serviceName, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        _calls.Enqueue($"stop:{serviceName}");
        if (!_services.TryGetValue(serviceName, out var service))
            return Task.FromResult(new ServiceControlResult(ServiceControlOutcome.NotFound, "the service does not exist"));
        if (service.OnStop?.Invoke() is { } result)
            return Task.FromResult(result);
        service.Status = ServiceStatus.Stopped;
        return Task.FromResult(ServiceControlResult.Success);
    }

    public Task<ServiceControlResult> TryStartAsync(string serviceName, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        _calls.Enqueue($"start:{serviceName}");
        if (!_services.TryGetValue(serviceName, out var service))
            return Task.FromResult(new ServiceControlResult(ServiceControlOutcome.NotFound, "the service does not exist"));
        if (service.OnStart?.Invoke() is { } result)
            return Task.FromResult(result);
        service.Status = ServiceStatus.Running;
        return Task.FromResult(ServiceControlResult.Success);
    }

    public Task<ServiceStatus> GetStatusAsync(string serviceName, CancellationToken cancellationToken = default) =>
        Task.FromResult(_services.TryGetValue(serviceName, out var service) ? service.Status : ServiceStatus.Error);

    public Task<bool> ServiceExistsAsync(string serviceName, CancellationToken cancellationToken = default) =>
        Task.FromResult(_services.ContainsKey(serviceName));

    public Task StartAsync(string serviceName, CancellationToken cancellationToken = default) => TryStartAsync(serviceName, TimeSpan.Zero, cancellationToken);
    public Task StopAsync(string serviceName, CancellationToken cancellationToken = default) => TryStopAsync(serviceName, TimeSpan.Zero, cancellationToken);
    public Task RestartAsync(string serviceName, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<string?> GetVersionAsync(string serviceName, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    public Task<string?> GetExecutablePathAsync(string serviceName, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

    public sealed class FakeService
    {
        public ServiceStatus Status { get; set; }

        /// <summary>Result of <see cref="CheckControlAsync"/> (e.g. access denied).</summary>
        public ServiceControlResult Check { get; set; } = ServiceControlResult.Success;

        /// <summary>Replaces the default stop (which succeeds); return null to fall back to it.</summary>
        public Func<ServiceControlResult?>? OnStop { get; set; }

        /// <summary>Replaces the default start (which succeeds); return null to fall back to it.</summary>
        public Func<ServiceControlResult?>? OnStart { get; set; }
    }
}
