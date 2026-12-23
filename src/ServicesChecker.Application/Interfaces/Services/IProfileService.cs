using ServicesChecker.Domain.Entities;

namespace ServicesChecker.Application.Interfaces.Services;

/// <summary>
/// Loads the team profile (path from the SERVICESCHECKER_PROFILE variable, otherwise from settings)
/// and keeps the last good copy in profile-cache.json.
/// </summary>
public interface IProfileService
{
    /// <summary>
    /// Reads the profile with a time limit. An unreachable, broken or too-new profile falls back to the
    /// cached copy (same path only) or to an unavailable state; it never throws for those cases.
    /// </summary>
    Task<ProfileLoadResult> LoadAsync(CancellationToken cancellationToken = default);
}
