using System.Diagnostics;
using FluentAssertions;
using ServicesChecker.Infrastructure.Services;
using ServicesChecker.Infrastructure.Tests.TestSupport;

namespace ServicesChecker.Infrastructure.Tests.Services;

/// <summary>
/// A real process (the test helper in place of docker) with a kill step that reports a partly failed tree kill:
/// a real <see cref="AggregateException"/> from the operating system needs elevation.
/// </summary>
public class DockerCommandRunnerTests
{
    private readonly DockerCommandRunner _runner = new(HelperProcess.ExecutablePath, KillThenReportPartialFailure);

    [Fact]
    public async Task RunAsync_TimeoutAndTheProcessTreeCannotBeFullyKilled_ReturnsNoExitCode()
    {
        var result = await _runner.RunAsync("wait x", TimeSpan.FromSeconds(1));

        result.ExitCode.Should().BeNull();
        result.Output.Should().BeEmpty();
    }

    [Fact]
    public async Task RunAsync_CancelledAndTheProcessTreeCannotBeFullyKilled_ThrowsCancellation()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));

        var run = () => _runner.RunAsync("wait x", TimeSpan.FromSeconds(60), cts.Token);

        await run.Should().ThrowAsync<OperationCanceledException>();
    }

    private static void KillThenReportPartialFailure(Process process)
    {
        process.Kill(entireProcessTree: true);
        throw new AggregateException("a part of the process tree could not be terminated");
    }
}
