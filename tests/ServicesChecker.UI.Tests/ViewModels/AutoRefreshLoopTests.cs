using FluentAssertions;
using Moq;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.UI.Tests.TestDoubles;
using ServicesChecker.UI.ViewModels;

namespace ServicesChecker.UI.Tests.ViewModels;

/// <summary>Stop and Start of the auto-refresh loops while a refresh is still running.</summary>
public class AutoRefreshLoopTests
{
    private static readonly TimeSpan ServicesInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ConfigurationInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan StatisticsInterval = TimeSpan.FromSeconds(30);

    private readonly AutoRefreshClock _clock = new();

    [Fact]
    public async Task StartAutoRefresh_ServicesRestartedDuringRefresh_LeavesOneLoop()
    {
        var (viewModel, refresh) = CreateServices();
        viewModel.StartAutoRefresh();
        await _clock.Timers.ReachedAsync(1);
        _clock.Advance(ServicesInterval);
        await refresh.Calls.ReachedAsync(1);
        var replacedLoop = viewModel.AutoRefreshTask;

        viewModel.StopAutoRefresh();
        viewModel.StartAutoRefresh();
        await _clock.Timers.ReachedAsync(2);
        refresh.Release();
        await Task.WhenAny(replacedLoop, _clock.Timers.ReachedAsync(3));

        // The first timer has already fired.
        await AdvanceOneCycleAsync(ServicesInterval, waitingLoops: _clock.Timers.Count - 1);

        refresh.Calls.Count.Should().Be(2, "only the loop started last refreshes");
        replacedLoop.Status.Should().Be(TaskStatus.RanToCompletion);
        viewModel.StopAutoRefresh();
    }

    [Fact]
    public async Task StartAutoRefresh_ConfigurationRestartedDuringRefresh_LeavesOneLoop()
    {
        var (viewModel, refresh) = CreateConfiguration();

        await AssertRestartLeavesOneLoopAsync(viewModel.StartAutoRefresh, viewModel.StopAutoRefresh,
            () => viewModel.AutoRefreshTask, refresh.Calls, refresh.Release, ConfigurationInterval);
    }

    [Fact]
    public async Task StartAutoRefresh_StatisticsRestartedDuringRefresh_LeavesOneLoop()
    {
        var (viewModel, refresh) = CreateStatistics();

        await AssertRestartLeavesOneLoopAsync(viewModel.StartAutoRefresh, viewModel.StopAutoRefresh,
            () => viewModel.AutoRefreshTask, refresh.Calls, refresh.Release, StatisticsInterval);
    }

    [Fact]
    public async Task StopAutoRefresh_ServicesDuringRefresh_EndsLoopWithoutFurtherRefresh()
    {
        var (viewModel, refresh) = CreateServices();
        viewModel.StartAutoRefresh();
        await _clock.Timers.ReachedAsync(1);
        _clock.Advance(ServicesInterval);
        await refresh.Calls.ReachedAsync(1);

        await AssertStopEndsLoopAsync(viewModel.StopAutoRefresh, viewModel.AutoRefreshTask,
            refresh.Calls, refresh.Release, ServicesInterval);
    }

    [Fact]
    public async Task StopAutoRefresh_ConfigurationDuringRefresh_EndsLoopWithoutFurtherRefresh()
    {
        var (viewModel, refresh) = CreateConfiguration();
        viewModel.StartAutoRefresh();
        await refresh.Calls.ReachedAsync(1);

        await AssertStopEndsLoopAsync(viewModel.StopAutoRefresh, viewModel.AutoRefreshTask,
            refresh.Calls, refresh.Release, ConfigurationInterval);
    }

    [Fact]
    public async Task StopAutoRefresh_StatisticsDuringRefresh_EndsLoopWithoutFurtherRefresh()
    {
        var (viewModel, refresh) = CreateStatistics();
        viewModel.StartAutoRefresh();
        await refresh.Calls.ReachedAsync(1);

        await AssertStopEndsLoopAsync(viewModel.StopAutoRefresh, viewModel.AutoRefreshTask,
            refresh.Calls, refresh.Release, StatisticsInterval);
    }

    /// <summary>For the loops that refresh first and then wait.</summary>
    private async Task AssertRestartLeavesOneLoopAsync(Action start, Action stop, Func<Task> currentLoop,
        SignallingCounter calls, Action release, TimeSpan interval)
    {
        start();
        await calls.ReachedAsync(1);
        var replacedLoop = currentLoop();

        stop();
        start();
        await calls.ReachedAsync(2);
        await _clock.Timers.ReachedAsync(1);
        release();
        await Task.WhenAny(replacedLoop, _clock.Timers.ReachedAsync(2));

        await AdvanceOneCycleAsync(interval, waitingLoops: _clock.Timers.Count);

        calls.Count.Should().Be(3, "only the loop started last refreshes");
        replacedLoop.Status.Should().Be(TaskStatus.RanToCompletion);
        stop();
    }

    private async Task AssertStopEndsLoopAsync(Action stop, Task loop, SignallingCounter calls, Action release,
        TimeSpan interval)
    {
        stop();
        release();
        await Task.WhenAny(loop).WaitAsync(TimeSpan.FromSeconds(30));
        _clock.Advance(interval);

        loop.Status.Should().Be(TaskStatus.RanToCompletion);
        calls.Count.Should().Be(1);
    }

    /// <summary>Fires the waiting loops and returns once each of them has refreshed and waits again.</summary>
    private async Task AdvanceOneCycleAsync(TimeSpan interval, int waitingLoops)
    {
        var rearmed = _clock.Timers.Count + waitingLoops;
        _clock.Advance(interval);
        await _clock.Timers.ReachedAsync(rearmed);
    }

    private (ServicesTabViewModel, GatedRefresh<ServiceStatus>) CreateServices()
    {
        var repository = new Mock<IServiceRepository>();
        repository.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new ServiceInfo { Name = "http://localhost/health", Type = ServiceType.RestEndpoint }]);
        var feature = new Mock<IDockerFeatureService>();
        feature.Setup(x => x.GetStateAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DockerFeatureState(DockerMode.Disabled, false, DockerAvailability.NotInstalled));
        var checker = new Mock<IRestEndpointChecker>();
        checker.Setup(x => x.CheckHealthAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceStatus.Running);

        var viewModel = new ServicesTabViewModel(repository.Object, Mock.Of<IWindowsServiceManager>(),
            checker.Object, Mock.Of<IDockerContainerManager>(), Mock.Of<ISettingsRepository>(),
            Mock.Of<IClipboardService>(), new FakeMergedConfiguration(repository.Object), feature.Object, _clock);

        // Gated only now: the constructor has already made its own refresh.
        var refresh = new GatedRefresh<ServiceStatus>(ServiceStatus.Running);
        checker.Setup(x => x.CheckHealthAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(refresh.InvokeAsync);
        return (viewModel, refresh);
    }

    private (ConfigurationTabViewModel, GatedRefresh<IReadOnlyList<LogFileInfo>>) CreateConfiguration()
    {
        var repository = new Mock<ILogFileRepository>();
        repository.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var settings = new Mock<ISettingsRepository>();
        settings.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());

        var viewModel = new ConfigurationTabViewModel(repository.Object, Mock.Of<IFileSystemService>(),
            new FakeMergedConfiguration(logFiles: repository.Object), settings.Object,
            Mock.Of<IEnvironmentVariables>(), _clock);

        var refresh = new GatedRefresh<IReadOnlyList<LogFileInfo>>([]);
        repository.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>())).Returns(refresh.InvokeAsync);
        return (viewModel, refresh);
    }

    private (StatisticsTabViewModel, GatedRefresh<DockerStorageInfo>) CreateStatistics()
    {
        var feature = new Mock<IDockerFeatureService>();
        feature.Setup(x => x.GetStateAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DockerFeatureState(DockerMode.Enabled, true, DockerAvailability.Running));
        var refresh = new GatedRefresh<DockerStorageInfo>(new DockerStorageInfo());
        var storage = new Mock<IDockerStorageService>();
        storage.Setup(x => x.GetStorageInfoAsync(It.IsAny<CancellationToken>())).Returns(refresh.InvokeAsync);

        return (new StatisticsTabViewModel(storage.Object, feature.Object, _clock), refresh);
    }
}
