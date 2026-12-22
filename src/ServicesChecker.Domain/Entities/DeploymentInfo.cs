namespace ServicesChecker.Domain.Entities;

/// <summary>
/// What the deploy state says about a deployment and its source, for the UI and the MCP server.
/// Read from the state only (no access to the source share).
/// </summary>
/// <param name="DeployedVersion">Version of the last package whose deployment fully succeeded; null when none.</param>
/// <param name="InstalledVersion">Version whose files are in the installation now (may differ after a failed run).</param>
/// <param name="InstalledSucceeded">Whether the run that installed <paramref name="InstalledVersion"/> succeeded.</param>
/// <param name="FetchedVersion">Version of the last fetch of the source; null when never fetched or without a version.</param>
/// <param name="NewerFetched">
/// The fetched package differs from the one deployed last (spec: "newer" = fetched differs from deployed,
/// a missing identity on either side counts as different).
/// </param>
/// <param name="PendingBackup">The latest backup is pending: an earlier run did not finish and must be restored first.</param>
/// <param name="BackupCount">Number of registered backups (complete and pending).</param>
/// <param name="FetchId">
/// Id of the last fetch of the source (<see cref="SourceState.FetchId"/>), what a deploy confirmation is bound to;
/// null when the source was never fetched or what its folder holds is unknown.
/// </param>
public sealed record DeploymentInfo(
    string Name,
    string From,
    string? DeployedIdentity,
    string? DeployedVersion,
    DateTimeOffset? DeployedAt,
    string? InstalledVersion,
    bool InstalledSucceeded,
    string? FetchedIdentity,
    string? FetchedVersion,
    DateTimeOffset? FetchedAt,
    bool NewerFetched,
    bool PendingBackup,
    int BackupCount,
    string? FetchId = null);
