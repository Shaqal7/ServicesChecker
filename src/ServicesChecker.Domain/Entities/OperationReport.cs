using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Domain.Entities;

/// <summary>
/// Result of one operation: returned to the caller (UI, MCP) and appended to the operation log.
/// Errors and warnings are codes with arguments; texts are produced by the presentation layer.
/// </summary>
public sealed class OperationReport
{
    /// <summary>Kind of operation, e.g. <c>fetch</c>, <c>deploy</c>, <c>rollback</c>, <c>update</c>, an MCP tool name.</summary>
    public string Operation { get; set; } = string.Empty;

    /// <summary>Name of the configuration item the operation works on (empty when it has none).</summary>
    public string Target { get; set; } = string.Empty;

    public OperationStatus Status { get; set; } = OperationStatus.Success;

    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }

    public List<OperationStep> Steps { get; set; } = [];

    /// <summary>Differences of compared files that were not overwritten.</summary>
    public List<FileDifference> FileDifferences { get; set; } = [];

    /// <summary>Output of a command run by the operation (already limited to the last lines).</summary>
    public List<string> CommandOutput { get; set; } = [];

    public List<OperationMessage> Errors { get; set; } = [];
    public List<OperationMessage> Warnings { get; set; } = [];
}

/// <summary>One step of an operation with its timing.</summary>
public sealed record OperationStep(
    string Code,
    IReadOnlyList<string> Arguments,
    DateTimeOffset StartedAt,
    TimeSpan Duration,
    StepResult Result);

/// <summary>A compared file that differs between the package and the installation.</summary>
/// <param name="DiffLines">The line difference, cut to a number of lines and each line to a length.</param>
/// <param name="Truncated">Lines were left out or shortened.</param>
/// <param name="Binary">One of the files is binary: no line difference is computed.</param>
public sealed record FileDifference(
    string RelativePath,
    string PackagePath,
    string InstalledPath,
    IReadOnlyList<string> DiffLines,
    bool Truncated,
    bool Binary = false);
