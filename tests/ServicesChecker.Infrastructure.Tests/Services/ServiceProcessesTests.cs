using FluentAssertions;
using ServicesChecker.Infrastructure.Services;
using ServicesChecker.Infrastructure.Tests.TestSupport;

namespace ServicesChecker.Infrastructure.Tests.Services;

/// <summary>Waiting for the processes of stopped services, with helper processes in place of the services' ones.</summary>
public class ServiceProcessesTests : IDisposable
{
    private static readonly TimeSpan LongTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(200);
    private readonly TempAppDirectory _app = new();
    private readonly List<HelperProcess> _helpers = [];
    private readonly ServiceProcesses _processes = new();

    public void Dispose()
    {
        _helpers.ForEach(h => h.Dispose());
        _app.Dispose();
    }

    [Fact]
    public void WaitForExit_NothingTracked_ReturnsAtOnce()
    {
        _processes.Track($"sc-none-{Guid.NewGuid():N}");

        _processes.WaitForExit("Svc A", LongTimeout).Should().BeTrue();
    }

    [Fact]
    public async Task WaitForExit_ProcessRuns_TimesOutUntilTheProcessEnds()
    {
        var process = await StartAsync();
        _processes.Track(["Svc A"], process.Id);

        _processes.WaitForExit("Svc A", ShortTimeout).Should().BeFalse();
        _processes.WaitForExit("svc a", ShortTimeout).Should().BeFalse("the process is remembered until it has ended");
        _processes.WaitForExit("Svc B", ShortTimeout).Should().BeTrue("the process belongs to another service");

        var waiting = Task.Run(() => _processes.WaitForExit("Svc A", LongTimeout));
        await process.KillAsync();
        (await waiting).Should().BeTrue();
        _processes.WaitForExit("Svc A", TimeSpan.Zero).Should().BeTrue();
    }

    [Fact]
    public async Task WaitForExit_ServiceStartedAgainWhileItsOldProcessRuns_WaitsForBoth()
    {
        var old = await StartAsync();
        var current = await StartAsync();
        _processes.Track(["Svc A"], old.Id);
        _processes.Track(["Svc A"], current.Id);

        await current.KillAsync();
        _processes.WaitForExit("Svc A", ShortTimeout).Should().BeFalse();

        await old.KillAsync();
        _processes.WaitForExit("Svc A", LongTimeout).Should().BeTrue();
    }

    [Fact]
    public async Task WaitForExit_ProcessOfADependentService_IsWaitedForUnderBothNames()
    {
        var process = await StartAsync();
        _processes.Track(["Svc A", "Svc B"], process.Id);

        _processes.WaitForExit("Svc A", ShortTimeout).Should().BeFalse();
        _processes.WaitForExit("Svc B", ShortTimeout).Should().BeFalse();

        await process.KillAsync();
        _processes.WaitForExit("Svc A", LongTimeout).Should().BeTrue();
        _processes.WaitForExit("Svc B", LongTimeout).Should().BeTrue();
    }

    private async Task<HelperProcess> StartAsync()
    {
        var helper = HelperProcess.Start("wait", _app.Path);
        _helpers.Add(helper);
        (await helper.ReadLineAsync()).Should().Be("READY");
        return helper;
    }
}
