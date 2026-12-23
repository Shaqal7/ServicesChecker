using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Application.Interfaces.Services;

/// <summary>
/// Manages Windows services - start, stop, restart and status checking.
/// </summary>
public interface IWindowsServiceManager
{
    Task<ServiceStatus> GetStatusAsync(string serviceName, CancellationToken cancellationToken = default);
    Task StartAsync(string serviceName, CancellationToken cancellationToken = default);
    Task StopAsync(string serviceName, CancellationToken cancellationToken = default);
    Task RestartAsync(string serviceName, CancellationToken cancellationToken = default);
    Task<string?> GetVersionAsync(string serviceName, CancellationToken cancellationToken = default);
    Task<string?> GetExecutablePathAsync(string serviceName, CancellationToken cancellationToken = default);
    Task<bool> ServiceExistsAsync(string serviceName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks, without changing the service, that it exists and that the current user may stop and start it.
    /// Never throws: a missing service, missing rights or another failure is the result.
    /// </summary>
    Task<ServiceControlResult> CheckControlAsync(string serviceName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stops the service (an already stopped one succeeds at once; a stop in progress is waited for) and waits up to
    /// <paramref name="timeout"/> for it to stop. Never throws: <see cref="Domain.Enums.ServiceControlOutcome.Timeout"/>
    /// when it is still running, <see cref="Domain.Enums.ServiceControlOutcome.AccessDenied"/> without rights.
    /// </summary>
    Task<ServiceControlResult> TryStopAsync(string serviceName, TimeSpan timeout, CancellationToken cancellationToken = default);

    /// <summary>Starts the service and waits up to <paramref name="timeout"/> for it to run. Never throws.</summary>
    Task<ServiceControlResult> TryStartAsync(string serviceName, TimeSpan timeout, CancellationToken cancellationToken = default);
}
