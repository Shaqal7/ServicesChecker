namespace ServicesChecker.Application.Interfaces.Services;

/// <summary>
/// The only place that starts the <c>docker</c> command. Kept apart so that callers can prove that no
/// <c>docker</c> process is started when Docker is switched off.
/// </summary>
public interface IDockerCommandRunner
{
    /// <summary>Whether the <c>docker</c> command can be found. Never starts a process.</summary>
    bool IsCommandAvailable();

    /// <summary>Runs <c>docker</c> with the arguments; never throws for a command that cannot start or times out.</summary>
    Task<DockerCommandResult> RunAsync(string arguments, TimeSpan timeout, CancellationToken cancellationToken = default);
}

/// <param name="ExitCode">Exit code; null when the process did not start, timed out or was killed.</param>
/// <param name="Output">Standard output.</param>
public sealed record DockerCommandResult(int? ExitCode, string Output);
