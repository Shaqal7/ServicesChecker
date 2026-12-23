using ServicesChecker.Domain.Entities;

namespace ServicesChecker.Application.Interfaces.Services;

public interface IUpdateService
{
    string GetCurrentVersion();

    Task<UpdateInfo?> CheckForUpdateAsync(CancellationToken cancellationToken = default);

    Task<string> DownloadUpdateAsync(
        UpdateInfo updateInfo,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts the update script and ends the process, or returns a blocked result without changing anything
    /// when other processes of the same executable are running.
    /// </summary>
    UpdateApplyResult ApplyUpdateAndRestart(string stagingPath);
}
