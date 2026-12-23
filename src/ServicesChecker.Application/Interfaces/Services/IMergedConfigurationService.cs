using ServicesChecker.Domain.Entities;

namespace ServicesChecker.Application.Interfaces.Services;

/// <summary>
/// Provides the profile merged with local configuration: services, log files, package sources and
/// deployments, each with its origin, plus the list of rejected entries.
/// </summary>
public interface IMergedConfigurationService
{
    /// <param name="refreshProfile">Reload the profile; otherwise the last loaded result is reused.</param>
    Task<MergedConfiguration> GetAsync(bool refreshProfile = false, CancellationToken cancellationToken = default);
}
