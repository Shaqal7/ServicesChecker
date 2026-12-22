using System.Diagnostics;
using FluentAssertions;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Infrastructure.Operations;
using ServicesChecker.Infrastructure.Services;
using ServicesChecker.Infrastructure.Tests.TestSupport;

namespace ServicesChecker.Infrastructure.Tests.Services;

/// <summary>Real processes: the test helper executable (and copies of it with unique names for kills).</summary>
public class ProcessRunnerTests
{
    private readonly ProcessRunner _runner = new();
    private static string WorkingDirectory => AppContext.BaseDirectory;

    [Fact]
    public async Task RunAsync_CommandWritesLines_ReturnsExitCodeAndOutputInOrder()
    {
        var result = await _runner.RunAsync(Request("exit x 7 one two three"));

        result.StartError.Should().BeNull();
        result.ExitCode.Should().Be(7);
        result.TimedOut.Should().BeFalse();
        result.Output.Should().Equal("one", "two", "three");
        result.OutputTruncated.Should().BeFalse();
    }

    [Fact]
    public async Task RunAsync_MoreLinesThanTheLimit_KeepsTheLastLines()
    {
        var result = await _runner.RunAsync(Request("exit x 0 one two three four") with { MaxOutputLines = 2 });

        result.ExitCode.Should().Be(0);
        result.Output.Should().Equal("three", "four");
        result.OutputTruncated.Should().BeTrue();
    }

    [Fact]
    public async Task RunAsync_LineLongerThanTheLimit_IsCutWithTheMarker()
    {
        var result = await _runner.RunAsync(Request("exit x 0 abcdefghijkl short") with { MaxOutputLineLength = 5 });

        result.ExitCode.Should().Be(0);
        result.Output.Should().Equal("abcde" + LineDiff.CutMarker, "short");
        result.OutputTruncated.Should().BeTrue();
    }

    [Fact]
    public async Task RunAsync_CommandReadsStandardInput_GetsEndOfInputAtOnce()
    {
        var result = await _runner.RunAsync(Request("read-stdin x", TimeSpan.FromSeconds(30))).WaitAsync(TimeSpan.FromSeconds(25));

        result.ExitCode.Should().Be(0);
        result.Output.Should().Equal("READ 0");
    }

    [Fact]
    public async Task RunAsync_Timeout_KillsTheProcessWithItsChildren()
    {
        var result = await _runner.RunAsync(Request("spawn-child x", TimeSpan.FromSeconds(2)));

        result.TimedOut.Should().BeTrue();
        result.ExitCode.Should().BeNull();
        var child = result.Output.Should().Contain(l => l.StartsWith("CHILD ")).Which;
        IsRunning(int.Parse(child["CHILD ".Length..], System.Globalization.CultureInfo.InvariantCulture)).Should().BeFalse();
    }

    [Fact]
    public async Task RunAsync_Cancelled_KillsTheProcess()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));

        var result = await _runner.RunAsync(Request("wait x", TimeSpan.FromSeconds(60)), cts.Token);

        result.Cancelled.Should().BeTrue();
        result.TimedOut.Should().BeFalse();
        result.ExitCode.Should().BeNull();
    }

    [Fact]
    public async Task RunAsync_MissingExecutable_ReturnsStartErrorInsteadOfThrowing()
    {
        var result = await _runner.RunAsync(new CommandRequest(
            Path.Combine(WorkingDirectory, "missing-command.exe"), null, WorkingDirectory, TimeSpan.FromSeconds(5)));

        result.StartError.Should().NotBeNullOrEmpty();
        result.ExitCode.Should().BeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task KillByNameAsync_NameWithOrWithoutExe_KillsTheProcess(bool withExe)
    {
        var name = $"sc-kill-{Guid.NewGuid():N}"[..20];
        using var process = HelperProcess.StartNamed(name, "wait", WorkingDirectory);
        (await process.ReadLineAsync()).Should().Be("READY");

        var killed = await _runner.KillByNameAsync(withExe ? name + ".EXE" : name);

        killed.Should().Be(1);
        process.HasExited.Should().BeTrue();
    }

    [Fact]
    public async Task KillByNameAsync_ProcessWithAChildOfAnotherName_KillsOnlyTheNamedProcess()
    {
        var name = $"sc-kill-{Guid.NewGuid():N}"[..20];
        using var parent = HelperProcess.StartNamed(name, "spawn-child", WorkingDirectory);
        var line = await parent.ReadLineAsync();
        line.Should().StartWith("CHILD ");
        var childId = int.Parse(line["CHILD ".Length..], System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            var killed = await _runner.KillByNameAsync(name);

            killed.Should().Be(1);
            parent.HasExited.Should().BeTrue();
            IsRunning(childId).Should().BeTrue("only processes named in killOnStopTimeout are killed, not their children");
        }
        finally
        {
            KillById(childId);
        }
    }

    [Fact]
    public async Task KillByNameAsync_NoSuchProcess_ReturnsZero()
    {
        (await _runner.KillByNameAsync($"sc-none-{Guid.NewGuid():N}")).Should().Be(0);
    }

    private static CommandRequest Request(string arguments, TimeSpan? timeout = null) =>
        new(HelperProcess.ExecutablePath, arguments, WorkingDirectory, timeout ?? TimeSpan.FromSeconds(30));

    private static void KillById(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            process.Kill();
            process.WaitForExit(5000);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // already gone
        }
    }

    private static bool IsRunning(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.WaitForExit(5000);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
