namespace ServicesChecker.Application.Interfaces.Services;

/// <summary>
/// Runs and kills processes for deployments. A started process never shares the standard handles of
/// this process: its input is closed right after the start and its output and error are captured, so a
/// child cannot read from or write to the protocol pipes of the <c>--mcp</c> server.
/// </summary>
public interface IProcessRunner
{
    /// <summary>
    /// Kills every process with the given name, but not its child processes (they have other names and are not
    /// on the kill list). The name is compared with and without <c>.exe</c> alike; the current process is never
    /// killed. Returns the number of processes killed.
    /// </summary>
    Task<int> KillByNameAsync(string processName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs a command and waits for it. After <see cref="CommandRequest.Timeout"/> (or on cancellation)
    /// the process is killed with its tree. Never throws for a command that cannot start.
    /// </summary>
    Task<CommandRunResult> RunAsync(CommandRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// A command to run: absolute executable, argument string, working directory and limits: the last
/// <paramref name="MaxOutputLines"/> lines are kept, each cut to <paramref name="MaxOutputLineLength"/> characters
/// plus a cut marker.
/// </summary>
public sealed record CommandRequest(
    string FileName,
    string? Arguments,
    string WorkingDirectory,
    TimeSpan Timeout,
    int MaxOutputLines = 200,
    int MaxOutputLineLength = 500);

/// <summary>
/// Outcome of <see cref="IProcessRunner.RunAsync"/>. <see cref="Output"/> holds the last lines of standard
/// output and standard error in the order they arrived.
/// </summary>
/// <param name="OutputTruncated">Whether earlier lines were left out or a line was cut.</param>
/// <param name="ExitCode">Exit code; null when the process did not start or was killed.</param>
/// <param name="StartError">Why the process did not start; null when it started.</param>
public sealed record CommandRunResult(
    int? ExitCode,
    bool TimedOut,
    bool Cancelled,
    IReadOnlyList<string> Output,
    bool OutputTruncated,
    string? StartError);
