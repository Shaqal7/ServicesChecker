namespace ServicesChecker.Infrastructure.Operations;

/// <summary>Fixed timings and limits of <see cref="DeploymentService"/> (spec 5.3); tests shorten them.</summary>
public sealed class DeploymentOptions
{
    /// <summary>Time a program of <c>closeProcesses</c> gets to end after its window was asked to close; then it is killed.</summary>
    public TimeSpan CloseTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Extra wait for a service to stop after the processes of <c>killOnStopTimeout</c> were killed.</summary>
    public TimeSpan KillGracePeriod { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Pause between two checks of an endpoint that did not answer with 2xx.</summary>
    public TimeSpan VerifyRetryInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Lines of the post-deploy command output kept in the report (the last ones).</summary>
    public int MaxOutputLines { get; init; } = 200;

    /// <summary>Characters of one line of the post-deploy command output kept in the report (as for a difference line).</summary>
    public int MaxOutputLineLength { get; init; } = 500;

    /// <summary>Lines of a compared file difference kept in the report.</summary>
    public int MaxDiffLines { get; init; } = 100;

    /// <summary>Characters of one line of a compared file difference kept in the report (a minified file is one line).</summary>
    public int MaxDiffLineLength { get; init; } = 500;
}
