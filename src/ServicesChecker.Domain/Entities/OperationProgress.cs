namespace ServicesChecker.Domain.Entities;

/// <summary>A progress event of a running operation: a step that starts or a file that was processed.</summary>
public sealed record OperationProgress(string Target, string Code, IReadOnlyList<string> Arguments);
