using System.Diagnostics;
using FluentAssertions;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Infrastructure.Services;
using ServicesChecker.Infrastructure.Tests.TestSupport;

namespace ServicesChecker.Infrastructure.Tests.Services;

/// <summary>
/// Closing programs of an installation, with copies of the test helper under unique names in temporary folders, so no
/// other process can match.
/// </summary>
public class ProcessCloseTests : IDisposable
{
    private static readonly TimeSpan LongTimeout = TimeSpan.FromSeconds(60);
    private readonly TempAppDirectory _app = new();
    private readonly List<IDisposable> _cleanup = [];
    private readonly ProcessRunner _runner = new();
    private readonly string _name = $"sc-close-{Guid.NewGuid():N}"[..20];
    private readonly string _install;

    public ProcessCloseTests()
    {
        _install = Path.Combine(_app.Path, "AppA");
        Directory.CreateDirectory(_install);
    }

    public void Dispose()
    {
        foreach (var item in _cleanup)
            item.Dispose();
        _app.Dispose();
    }

    [Theory]
    [InlineData("")]
    [InlineData(".EXE")]
    public async Task CloseAsync_ProgramWithAWindow_IsAskedToCloseAndNotKilled(string extension)
    {
        var process = await StartAsync(_install, "window", "close");

        var result = await _runner.CloseAsync([_name + extension], _install, LongTimeout);

        Expect(result, closed: 1, killed: 0);
        (await process.ReadLineAsync()).Should().Be("CLOSING");
        process.HasExited.Should().BeTrue();
    }

    [Fact]
    public async Task CloseAsync_ProgramIgnoresTheRequest_IsKilledAfterTheTimeout()
    {
        var process = await StartAsync(_install, "window", "ignore");
        var clock = Stopwatch.StartNew();

        var result = await _runner.CloseAsync([_name], _install, TimeSpan.FromSeconds(1));

        Expect(result, closed: 0, killed: 1);
        clock.Elapsed.Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(1));
        (await process.ReadLineAsync()).Should().Be("IGNORED");
        process.HasExited.Should().BeTrue();
    }

    [Fact]
    public async Task CloseAsync_ProgramWithoutAWindow_IsKilledWithoutWaiting()
    {
        var process = await StartAsync(_install, "wait");

        var result = await _runner.CloseAsync([_name], _install, TimeSpan.FromMinutes(10)).WaitAsync(LongTimeout);

        Expect(result, closed: 0, killed: 1);
        process.HasExited.Should().BeTrue();
    }

    [Fact]
    public async Task CloseAsync_SameNameInAnotherInstallation_IsLeftRunning()
    {
        // The other folder starts with the name of this one, as a second installation next to the first may.
        var other = await StartAsync(Path.Combine(_app.Path, "AppA_2"), "window", "close");
        var own = await StartAsync(Path.Combine(_install, "bin"), "window", "close");

        var result = await _runner.CloseAsync([_name], _install, LongTimeout);

        Expect(result, closed: 1, killed: 0);
        own.HasExited.Should().BeTrue();
        other.HasExited.Should().BeFalse();
        _runner.FindUnclosable([_name], _install).Should().BeEmpty();
    }

    [Fact]
    public async Task CloseAsync_InstallFolderIsAJunction_ClosesTheProgramRunningFromItsTarget()
    {
        var process = await StartAsync(_install, "window", "close");
        var link = Path.Combine(_app.Path, "link");
        using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{_install}\"") { CreateNoWindow = true })!)
            await mklink.WaitForExitAsync();
        try
        {
            var result = await _runner.CloseAsync([_name], link, LongTimeout);

            Expect(result, closed: 1, killed: 0);
            process.HasExited.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [Fact]
    public async Task CloseAsync_OneOfTheProgramsMayNotBeClosed_ClosesNone()
    {
        // services.exe is a protected process, so nothing here can end it; the root of its drive holds both processes.
        var process = await StartAsync(_install, "window", "close");

        var result = await _runner.CloseAsync([_name, "services.exe"], Path.GetPathRoot(Environment.SystemDirectory)!, LongTimeout);

        result.Should().BeEquivalentTo(new ProcessCloseResult(0, 0, ["services.exe"], []));
        result.Succeeded.Should().BeFalse();
        process.HasExited.Should().BeFalse();
    }

    [Fact]
    public async Task CloseAsync_ProgramStartsAgainWhenItIsClosed_IsReportedAsStillRunning()
    {
        await StartAsync(_install, "window", "restart");
        try
        {
            var result = await _runner.CloseAsync([_name], _install, LongTimeout);

            result.Should().BeEquivalentTo(new ProcessCloseResult(1, 0, [], [_name]));
            result.Succeeded.Should().BeFalse();
        }
        finally
        {
            await _runner.KillByNameAsync(_name);
        }
    }

    [Fact]
    public async Task CloseAsync_ProgramThatIsAlreadyEnding_IsWaitedForUntilItReleasesItsFiles()
    {
        // Windows sets the exit code first and releases the files at the end; freeing much memory in between takes time.
        var process = await StartAsync(_install, "memory", "1000");
        using var own = Process.GetProcessById(process.Id);
        own.Kill();

        var result = await _runner.CloseAsync([_name], _install, LongTimeout);

        result.Succeeded.Should().BeTrue();
        result.Killed.Should().Be(0, "it was ending before it was looked up");
        own.WaitForExit(0).Should().BeTrue("a program that still holds its files is not closed yet");
    }

    [Fact]
    public async Task CloseAsync_ProgramOfAnotherInstallationIsEnding_IsNotCountedAsClosed()
    {
        // Windows no longer tells the path of a process that is ending, so it cannot be told apart, only waited for.
        var process = await StartAsync(Path.Combine(_app.Path, "AppA_2"), "memory", "1000");
        using var other = Process.GetProcessById(process.Id);
        other.Kill();

        Expect(await _runner.CloseAsync([_name], _install, LongTimeout), closed: 0, killed: 0);
    }

    [Fact]
    public async Task CloseAsync_NothingRunning_ClosesNothing()
    {
        Expect(await _runner.CloseAsync([_name], _install, LongTimeout), closed: 0, killed: 0);
    }

    [Fact]
    public async Task FindUnclosable_ProgramThatMayBeClosed_IsNotListedAndKeepsRunning()
    {
        var process = await StartAsync(_install, "window", "close");

        _runner.FindUnclosable([_name], _install).Should().BeEmpty();

        process.HasExited.Should().BeFalse();
    }

    [Fact]
    public void FindUnclosable_ProtectedProcessOfTheFolder_IsListed()
    {
        // services.exe is a protected process: not even an administrator may end it. Only looked up, never closed.
        _runner.FindUnclosable(["services.exe"], Environment.SystemDirectory).Should().Equal("services.exe");
    }

    private static void Expect(ProcessCloseResult result, int closed, int killed)
    {
        result.Should().BeEquivalentTo(new ProcessCloseResult(closed, killed, [], []));
        result.Succeeded.Should().BeTrue();
    }

    private async Task<HelperProcess> StartAsync(string directory, string command, params string[] arguments)
    {
        var process = HelperProcess.StartIn(directory, _name, [command, _app.Path, .. arguments]);
        _cleanup.Add(process);
        (await process.ReadLineAsync()).Should().Be("READY");
        return process;
    }
}
