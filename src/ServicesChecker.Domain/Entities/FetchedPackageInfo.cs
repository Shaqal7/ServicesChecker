namespace ServicesChecker.Domain.Entities;

/// <summary>
/// What the deploy state says about the last fetch of a source, plus where its folder is.
/// <see cref="FetchedAt"/> is null when the source was never fetched (or the state was lost).
/// </summary>
public sealed record FetchedPackageInfo(
    string SourceName,
    string? Identity,
    string? Version,
    DateTimeOffset? FetchedAt,
    string? FolderPath,
    bool FolderExists);
