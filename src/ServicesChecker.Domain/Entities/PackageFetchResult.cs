namespace ServicesChecker.Domain.Entities;

/// <summary>
/// Outcome of fetching one package source: the report plus the identity and displayed version of the
/// picked package (null when nothing was picked, or for <c>wholeFolder</c>, which has no identity).
/// </summary>
public sealed record PackageFetchResult(
    OperationReport Report,
    string? Identity,
    string? Version,
    string? TargetPath);
