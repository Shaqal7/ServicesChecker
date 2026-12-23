using FluentAssertions;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Infrastructure.Configuration;
using ServicesChecker.Infrastructure.Operations;
using ServicesChecker.Infrastructure.Tests.TestSupport;

namespace ServicesChecker.Infrastructure.Tests.Operations;

public class FileOperationLockTests : IDisposable
{
    private readonly TempAppDirectory _app = new();
    private readonly FileOperationLock _lock;

    public FileOperationLockTests()
    {
        _lock = new FileOperationLock(_app.FileSystem);
    }

    public void Dispose() => _app.Dispose();

    [Fact]
    public void TryAcquire_FreeScope_ReturnsHandleThatHoldsIt()
    {
        var result = _lock.TryAcquire(OperationScope.Source("App A"));

        result.Acquired.Should().BeTrue();
        result.Error.Should().BeNull();
        using var handle = result.Handle!;
        handle.Holds(OperationScope.Source("app a")).Should().BeTrue();
        handle.Holds(OperationScope.Deployment("App A")).Should().BeFalse();
        handle.IsReleased.Should().BeFalse();
    }

    [Fact]
    public void TryAcquire_SameScopeTwiceInOneProcess_SecondIsOperationInProgress()
    {
        using var first = _lock.TryAcquire(OperationScope.Deployment("App A")).Handle!;

        var second = _lock.TryAcquire(OperationScope.Deployment("App A"));

        second.Acquired.Should().BeFalse();
        second.Error.Should().Be(new OperationMessage(OperationCodes.OperationInProgress, "App A"));
    }

    [Fact]
    public void TryAcquire_SameScopeThroughAnotherLockInstance_IsOperationInProgress()
    {
        using var first = _lock.TryAcquire(OperationScope.Deployment("App A")).Handle!;

        var second = new FileOperationLock(_app.FileSystem).TryAcquire(OperationScope.Deployment("App A"));

        second.Error!.Code.Should().Be(OperationCodes.OperationInProgress);
    }

    [Fact]
    public void TryAcquire_NameDifferingOnlyInCase_IsTheSameScope()
    {
        using var first = _lock.TryAcquire(OperationScope.Source("App A")).Handle!;

        _lock.TryAcquire(OperationScope.Source("APP a")).Acquired.Should().BeFalse();
    }

    [Fact]
    public void TryAcquire_DifferentScopes_DoNotCollide()
    {
        using var source = _lock.TryAcquire(OperationScope.Source("App A")).Handle!;

        using var deploymentSameName = _lock.TryAcquire(OperationScope.Deployment("App A")).Handle;
        using var otherSource = _lock.TryAcquire(OperationScope.Source("App B")).Handle;

        deploymentSameName.Should().NotBeNull();
        otherSource.Should().NotBeNull();
    }

    [Theory]
    [InlineData("..")]
    [InlineData(@"a\b/c:d*e?f""g<h>i|j")]
    [InlineData("CON")]
    [InlineData("  ")]
    public void TryAcquire_NameWithCharactersNotAllowedInFileNames_WorksAndStaysInLocksDirectory(string name)
    {
        using var handle = _lock.TryAcquire(OperationScope.Deployment(name)).Handle;

        handle.Should().NotBeNull();
        _lock.TryAcquire(OperationScope.Deployment(name)).Acquired.Should().BeFalse();
        Directory.GetFiles(_app.Path, "*", SearchOption.AllDirectories)
            .Should().OnlyContain(f => Path.GetDirectoryName(f) == _app.File(ConfigurationFiles.LocksDirectoryName));
    }

    [Fact]
    public void TryAcquire_VeryLongNames_DifferingOnlyAtTheEnd_AreDifferentScopes()
    {
        var common = new string('x', 400);

        using var first = _lock.TryAcquire(OperationScope.Source(common + "1")).Handle;
        using var second = _lock.TryAcquire(OperationScope.Source(common + "2")).Handle;

        first.Should().NotBeNull();
        second.Should().NotBeNull();
    }

    [Fact]
    public void TryAcquire_SeveralScopes_OneBusy_TakesNoneAndNamesTheBusyItem()
    {
        using var busy = _lock.TryAcquire(OperationScope.Source("Source A")).Handle!;

        var result = _lock.TryAcquire(OperationScope.Deployment("App A"), OperationScope.Source("Source A"));

        result.Error.Should().Be(new OperationMessage(OperationCodes.OperationInProgress, "Source A"));
        using var deployment = _lock.TryAcquire(OperationScope.Deployment("App A")).Handle;
        deployment.Should().NotBeNull("a failed multi-scope acquire must release what it took");
    }

    [Fact]
    public void TryAcquire_SeveralScopes_HandleHoldsAllAndReleasesAll()
    {
        var handle = _lock.TryAcquire(OperationScope.Deployment("App A"), OperationScope.Source("Source A")).Handle!;
        handle.Scopes.Should().HaveCount(2);
        handle.Holds(OperationScope.Source("Source A")).Should().BeTrue();

        handle.Dispose();

        handle.IsReleased.Should().BeTrue();
        handle.Holds(OperationScope.Source("Source A")).Should().BeFalse();
        using var again = _lock.TryAcquire(OperationScope.Deployment("App A"), OperationScope.Source("Source A")).Handle;
        again.Should().NotBeNull();
    }

    [Fact]
    public void Dispose_Twice_DoesNotThrow()
    {
        var handle = _lock.TryAcquire(OperationScope.Source("App A")).Handle!;

        handle.Dispose();
        var act = () => handle.Dispose();

        act.Should().NotThrow();
    }

    [Fact]
    public void Lock_ReleasedWhenOperationThrows()
    {
        var act = () =>
        {
            using var handle = _lock.TryAcquire(OperationScope.Deployment("App A")).Handle!;
            throw new InvalidOperationException("operation failed");
        };

        act.Should().Throw<InvalidOperationException>();
        using var again = _lock.TryAcquire(OperationScope.Deployment("App A")).Handle;
        again.Should().NotBeNull();
    }

    [Fact]
    public async Task Lock_ReleasedOnAnotherThreadAfterAwait()
    {
        // Acquired on a dedicated thread, released on a thread-pool thread after an await.
        var (handle, acquiringThread) = await Task.Factory.StartNew(
            () => (_lock.TryAcquire(OperationScope.Deployment("App A")).Handle!, Environment.CurrentManagedThreadId),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        var releasingThread = await Task.Run(async () =>
        {
            await Task.Delay(10).ConfigureAwait(false);
            handle.Dispose();
            return Environment.CurrentManagedThreadId;
        });

        releasingThread.Should().NotBe(acquiringThread);
        using var again = _lock.TryAcquire(OperationScope.Deployment("App A")).Handle;
        again.Should().NotBeNull();
    }

    [Fact]
    public async Task TryAcquire_ScopeHeldByAnotherProcess_IsOperationInProgress_UntilItReleases()
    {
        using var helper = HelperProcess.Start("lock", _app.Path, "deployment", "App A");
        (await helper.ReadLineAsync()).Should().Be("ACQUIRED");

        var whileHeld = _lock.TryAcquire(OperationScope.Deployment("app a"));
        using var otherScope = _lock.TryAcquire(OperationScope.Source("App A")).Handle;

        helper.SendLine();
        (await helper.ReadLineAsync()).Should().Be("RELEASED");
        await helper.WaitForExitAsync();
        using var afterRelease = _lock.TryAcquire(OperationScope.Deployment("App A")).Handle;

        whileHeld.Error.Should().Be(new OperationMessage(OperationCodes.OperationInProgress, "app a"));
        otherScope.Should().NotBeNull();
        afterRelease.Should().NotBeNull();
    }

    [Fact]
    public async Task TryAcquire_ScopeHeldInThisProcess_IsBusyForAnotherProcess()
    {
        using var held = _lock.TryAcquire(OperationScope.Source("App A")).Handle!;

        using var helper = HelperProcess.Start("lock", _app.Path, "source", "App A");

        (await helper.ReadLineAsync()).Should().Be($"BUSY {OperationCodes.OperationInProgress}");
    }

    [Fact]
    public async Task TryAcquire_AfterHoldingProcessWasKilled_Succeeds()
    {
        using var helper = HelperProcess.Start("lock", _app.Path, "deployment", "App A");
        (await helper.ReadLineAsync()).Should().Be("ACQUIRED");
        _lock.TryAcquire(OperationScope.Deployment("App A")).Acquired.Should().BeFalse();

        await helper.KillAsync();

        using var handle = _lock.TryAcquire(OperationScope.Deployment("App A")).Handle;
        handle.Should().NotBeNull();
    }

    [Fact]
    public void TryAcquire_LocksDirectoryCannotBeCreated_IsLockUnavailable()
    {
        // A file where the directory should be makes creating the directory fail.
        _app.Write(ConfigurationFiles.LocksDirectoryName, "not a directory");

        var result = _lock.TryAcquire(OperationScope.Deployment("App A"));

        result.Acquired.Should().BeFalse();
        result.Error!.Code.Should().Be(OperationCodes.LockUnavailable);
        result.Error.Arguments[0].Should().Be("deployment:App A");
    }

    [Fact]
    public void TryAcquire_NoScopes_Throws()
    {
        var act = () => _lock.TryAcquire();

        act.Should().Throw<ArgumentException>();
    }
}
