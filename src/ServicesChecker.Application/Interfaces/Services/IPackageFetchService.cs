using ServicesChecker.Domain.Entities;

namespace ServicesChecker.Application.Interfaces.Services;

/// <summary>
/// Fetches packages from their sources into the working folder (spec 5.2). Every fetch works in a
/// staging directory and replaces <c>packagesRoot\&lt;target&gt;</c> only after full success; on any error
/// or cancellation the previous target and the deploy state stay unchanged. Errors are returned in the
/// report, never thrown (except for a caller passing a lock handle that does not hold the source).
/// </summary>
public interface IPackageFetchService
{
    /// <summary>
    /// Fetches one source under the <c>source:&lt;name&gt;</c> lock and appends the report to the operation log.
    /// A held lock gives <see cref="OperationCodes.OperationInProgress"/> at once.
    /// </summary>
    /// <param name="force">Copy even when the picked package equals the last fetched one.</param>
    Task<PackageFetchResult> FetchAsync(
        string sourceName,
        bool force = false,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetches one source under a lock the caller already holds (the "update" action, which takes the
    /// source and deployment locks once for the whole action). The report is not logged: the caller
    /// includes it in its own report.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="heldLock"/> does not hold <c>source:&lt;name&gt;</c>.</exception>
    Task<PackageFetchResult> FetchUnderLockAsync(
        string sourceName,
        IOperationLockHandle heldLock,
        bool force = false,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetches every configured source independently, in configuration order: a failed source does not
    /// stop the others. Cancellation ends the run after the source being fetched (its report says so).
    /// </summary>
    Task<IReadOnlyList<PackageFetchResult>> FetchAllAsync(
        bool force = false,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>The last fetch of a source from the deploy state; null when the source is not configured.</summary>
    Task<FetchedPackageInfo?> GetFetchedAsync(string sourceName, CancellationToken cancellationToken = default);
}
