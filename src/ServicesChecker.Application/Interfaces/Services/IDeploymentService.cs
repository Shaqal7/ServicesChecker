using ServicesChecker.Domain.Entities;

namespace ServicesChecker.Application.Interfaces.Services;

/// <summary>
/// Deploys fetched packages into installation directories, restores the previous installation and runs
/// the "update" action (spec 5.3 - 5.5). Every operation takes its locks itself, appends its report to the
/// operation log and returns errors in the report instead of throwing.
/// <para>
/// Cancellation is honoured only until programs are closed and services stopped: from then on an operation always finishes in a
/// consistent state (the files, the services and the deploy state agree with the report).
/// </para>
/// </summary>
public interface IDeploymentService
{
    /// <summary>
    /// Deploys the fetched package of the deployment's source under the <c>deployment:</c> and <c>source:</c> locks.
    /// </summary>
    /// <param name="force">Deploy even when the fetched package is the one deployed last.</param>
    /// <param name="expectedPackage">
    /// Fetch id (<see cref="DeploymentInfo.FetchId"/>) of the fetched package the caller confirmed, empty when nothing
    /// was fetched; checked under the locks, and the deployment fails before any change when the source was fetched
    /// again since (<c>packageChanged</c>) or its folder holds a package the state does not record (<c>packageUnknown</c>). Null: no check.
    /// </param>
    Task<OperationReport> DeployAsync(
        string deploymentName,
        bool force = false,
        string? expectedPackage = null,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Restores the installation from the latest backup (also a pending one), sets the state to what the
    /// backup describes and removes the backup.
    /// </summary>
    Task<OperationReport> RollbackAsync(
        string deploymentName,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetches the deployment's source and deploys it, holding both locks once for the whole action. One report
    /// with the steps of both parts; <c>NoChange</c> when the package was up to date and already deployed.
    /// </summary>
    /// <param name="force">Passed to both the fetch and the deploy.</param>
    Task<OperationReport> UpdateAsync(
        string deploymentName,
        bool force = false,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>Deployed and fetched versions from the deploy state; null when the deployment is not configured.</summary>
    Task<DeploymentInfo?> GetInfoAsync(string deploymentName, CancellationToken cancellationToken = default);
}
