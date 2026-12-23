using System.Globalization;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using FluentAssertions;
using Moq;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;
using ServicesChecker.UI.Resources;
using ServicesChecker.UI.Tests.TestDoubles;
using ServicesChecker.UI.ViewModels;

namespace ServicesChecker.UI.Tests.ViewModels;

/// <summary>The auto-refresh of the Services tab while the service list changes, and after a failed refresh.</summary>
public class ServicesTabAutoRefreshTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan HangGuard = TimeSpan.FromSeconds(30);

    private readonly AutoRefreshClock _clock = new();
    private readonly Mock<IServiceRepository> _repository = new();
    private readonly Mock<IRestEndpointChecker> _checker = new();
    private readonly SignallingCounter _checks = new();
    private readonly FakeMergedConfiguration _merged;

    public ServicesTabAutoRefreshTests()
    {
        _repository.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        [
            new ServiceInfo { Name = "http://a/health", Type = ServiceType.RestEndpoint },
            new ServiceInfo { Name = "http://b/health", Type = ServiceType.RestEndpoint }
        ]);
        _checker.Setup(x => x.CheckHealthAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceStatus.Available);
        _merged = new FakeMergedConfiguration(_repository.Object);
    }

    [Fact]
    public async Task AutoRefresh_ServiceRemovedWhileRefreshWalksTheList_KeepsRefreshing()
    {
        var viewModel = Create();
        using var release = new ManualResetEventSlim();
        var firstCheckStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checkedNames = new List<string>();
        _checker.Setup(x => x.CheckHealthAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string name, CancellationToken _) =>
            {
                lock (checkedNames) checkedNames.Add(name);
                if (_checks.Increment() == 1)
                {
                    // Holds the refresh between the first and the second service of the list.
                    firstCheckStarted.SetResult();
                    release.Wait(HangGuard);
                }

                return Task.FromResult(ServiceStatus.Available);
            });
        viewModel.StartAutoRefresh();
        await _clock.Timers.ReachedAsync(1);

        // Another thread fires the timer: the refresh holds the thread that resumes the loop.
        var firing = Task.Run(() => _clock.Advance(Interval));
        await firstCheckStarted.Task.WaitAsync(HangGuard);
        await viewModel.RemoveServiceCommand.ExecuteAsync(viewModel.Services.Last());
        release.Set();
        await firing.WaitAsync(HangGuard);
        await Task.WhenAny(viewModel.AutoRefreshTask, _clock.Timers.ReachedAsync(2));
        viewModel.AutoRefreshTask.Exception.Should().BeNull();
        await _clock.Timers.ReachedAsync(2);

        _clock.Advance(Interval);
        await _clock.Timers.ReachedAsync(3);

        viewModel.AutoRefreshTask.IsCompleted.Should().BeFalse("the loop goes on after the list has changed");
        viewModel.ErrorMessage.Should().BeNull();
        lock (checkedNames)
            checkedNames.Should().Equal(["http://a/health", "http://b/health", "http://a/health"],
                "the cycle under way finishes its copy of the list and the next one checks the services that are left");
        viewModel.StopAutoRefresh();
    }

    [AvaloniaFact]
    public async Task AutoRefresh_StartedOnUiThread_RefreshesOnUiThread()
    {
        var viewModel = Create();
        var onUiThread = new List<bool>();
        _checker.Setup(x => x.CheckHealthAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                lock (onUiThread) onUiThread.Add(Dispatcher.UIThread.CheckAccess());
                _checks.Increment();
                return Task.FromResult(ServiceStatus.Unavailable);
            });
        foreach (var service in viewModel.Services)
            service.PropertyChanged += (_, _) => { lock (onUiThread) onUiThread.Add(Dispatcher.UIThread.CheckAccess()); };

        viewModel.StartAutoRefresh();
        await _clock.Timers.ReachedAsync(1);
        _clock.Advance(Interval);
        await _clock.Timers.ReachedAsync(2);
        viewModel.StopAutoRefresh();

        _checks.Count.Should().Be(2);
        viewModel.Services.Should().OnlyContain(s => s.Status == ServiceStatus.Unavailable);
        lock (onUiThread)
            onUiThread.Should().NotBeEmpty().And.OnlyContain(x => x,
                "the service list and the items bound to the view are touched on the UI thread only");
    }

    [Fact]
    public async Task AutoRefresh_RefreshThrows_ShowsErrorAndKeepsRefreshing()
    {
        var viewModel = Create();
        var saves = new SignallingCounter();
        _repository.SetupSequence(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException("read cancelled"))
            .ReturnsAsync([new ServiceInfo { Name = "http://a/health", Type = ServiceType.RestEndpoint }]);
        _repository.Setup(x => x.SaveAllAsync(It.IsAny<IEnumerable<ServiceInfo>>(), It.IsAny<CancellationToken>()))
            .Callback(() => saves.Increment())
            .Returns(Task.CompletedTask);
        viewModel.StartAutoRefresh();
        await _clock.Timers.ReachedAsync(1);

        _clock.Advance(Interval);
        await Task.WhenAny(viewModel.AutoRefreshTask, _clock.Timers.ReachedAsync(2));

        viewModel.AutoRefreshTask.IsCompleted.Should().BeFalse("a failed refresh does not end the loop");
        viewModel.ErrorMessage.Should().Be(string.Format(CultureInfo.CurrentCulture, Strings.ServicesAutoRefreshFailed, "read cancelled"));

        _clock.Advance(Interval);
        await saves.ReachedAsync(1);
        await _clock.Timers.ReachedAsync(3);
        viewModel.AutoRefreshTask.IsCompleted.Should().BeFalse();
        viewModel.ErrorMessage.Should().BeNull("a refresh that works again takes the message back");
        viewModel.StopAutoRefresh();
        await viewModel.AutoRefreshTask.WaitAsync(HangGuard);
    }

    [Fact]
    public async Task AutoRefresh_RefreshThrowsWhileAnotherErrorIsShown_KeepsThatError()
    {
        _merged.Problems.Add(new ConfigProblem(ConfigurationFiles.Services, ConfigProblem.WholeFileEntry, "corrupt"));
        var viewModel = Create();
        var shown = string.Format(CultureInfo.CurrentCulture, Strings.ServicesFileUnreadable, "corrupt");
        viewModel.ErrorMessage.Should().Be(shown);
        _repository.SetupSequence(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException("read cancelled"))
            .ReturnsAsync([]);
        viewModel.StartAutoRefresh();
        await _clock.Timers.ReachedAsync(1);

        _clock.Advance(Interval);
        await Task.WhenAny(viewModel.AutoRefreshTask, _clock.Timers.ReachedAsync(2));
        viewModel.ErrorMessage.Should().Be(shown);

        _clock.Advance(Interval);
        await _clock.Timers.ReachedAsync(3);
        viewModel.ErrorMessage.Should().Be(shown, "the loop takes back only its own message");
        viewModel.StopAutoRefresh();
    }

    [Fact]
    public async Task AutoRefresh_ServiceStoppedWhileItsCheckRuns_KeepsStopPending()
    {
        _repository.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() =>
            [new ServiceInfo { Name = "Spooler", Type = ServiceType.WindowsService }]);
        var manager = new Mock<IWindowsServiceManager>();
        manager.Setup(x => x.GetStatusAsync("Spooler", It.IsAny<CancellationToken>())).ReturnsAsync(ServiceStatus.Running);
        var viewModel = Create(manager.Object, expectedCount: 1);
        var service = viewModel.Services.Single();
        var check = new TaskCompletionSource<ServiceStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.Setup(x => x.GetStatusAsync("Spooler", It.IsAny<CancellationToken>()))
            .Returns(() => { _checks.Increment(); return check.Task; });
        manager.Setup(x => x.StopAsync("Spooler", It.IsAny<CancellationToken>())).Returns(stop.Task);
        viewModel.StartAutoRefresh();
        await _clock.Timers.ReachedAsync(1);
        _clock.Advance(Interval);
        await _checks.ReachedAsync(1);

        var stopping = viewModel.StopServiceCommand.ExecuteAsync(service);
        service.Status.Should().Be(ServiceStatus.StopPending);
        check.SetResult(ServiceStatus.Running);
        await _clock.Timers.ReachedAsync(2);

        service.Status.Should().Be(ServiceStatus.StopPending, "the check started before the stop is out of date");
        manager.Setup(x => x.GetStatusAsync("Spooler", It.IsAny<CancellationToken>())).ReturnsAsync(ServiceStatus.Stopped);
        stop.SetResult();
        await stopping.WaitAsync(HangGuard);
        service.Status.Should().Be(ServiceStatus.Stopped);
        viewModel.StopAutoRefresh();
    }

    [Fact]
    public async Task AutoRefresh_ServiceStoppedAndCheckedWhileItsCheckRuns_KeepsTheNewerStatus()
    {
        _repository.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() =>
            [new ServiceInfo { Name = "Spooler", Type = ServiceType.WindowsService }]);
        var manager = new Mock<IWindowsServiceManager>();
        manager.Setup(x => x.GetStatusAsync("Spooler", It.IsAny<CancellationToken>())).ReturnsAsync(ServiceStatus.Running);
        var viewModel = Create(manager.Object, expectedCount: 1);
        var service = viewModel.Services.Single();
        var check = new TaskCompletionSource<ServiceStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.Setup(x => x.GetStatusAsync("Spooler", It.IsAny<CancellationToken>()))
            .Returns(() => _checks.Increment() == 1 ? check.Task : Task.FromResult(ServiceStatus.Stopped));
        manager.Setup(x => x.StopAsync("Spooler", It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        viewModel.StartAutoRefresh();
        await _clock.Timers.ReachedAsync(1);
        _clock.Advance(Interval);
        await _checks.ReachedAsync(1);

        await viewModel.StopServiceCommand.ExecuteAsync(service);
        service.Status.Should().Be(ServiceStatus.Stopped);
        check.SetResult(ServiceStatus.Running);
        await _clock.Timers.ReachedAsync(2);

        service.Status.Should().Be(ServiceStatus.Stopped, "the check begun before the stop is out of date");
        viewModel.StopAutoRefresh();
    }

    [Fact]
    public async Task AutoRefresh_OwnErrorReplacedByAnother_KeepsTheOtherAfterRecovery()
    {
        var viewModel = Create();
        _repository.SetupSequence(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException("read cancelled"))
            .ReturnsAsync([]);
        viewModel.StartAutoRefresh();
        await _clock.Timers.ReachedAsync(1);
        _clock.Advance(Interval);
        await _clock.Timers.ReachedAsync(2);
        viewModel.ErrorMessage.Should().Contain("read cancelled");

        await viewModel.CopyVersionCommand.ExecuteAsync(null);
        var other = viewModel.ErrorMessage;
        other.Should().NotContain("read cancelled");
        _clock.Advance(Interval);
        await _clock.Timers.ReachedAsync(3);

        viewModel.ErrorMessage.Should().Be(other, "the loop takes back only its own message");
        viewModel.StopAutoRefresh();
    }

    private ServicesTabViewModel Create(IWindowsServiceManager? manager = null, int expectedCount = 2)
    {
        var feature = new Mock<IDockerFeatureService>();
        feature.Setup(x => x.GetStateAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DockerFeatureState(DockerMode.Disabled, false, DockerAvailability.NotInstalled));

        var viewModel = new ServicesTabViewModel(_repository.Object, manager ?? Mock.Of<IWindowsServiceManager>(),
            _checker.Object, Mock.Of<IDockerContainerManager>(), Mock.Of<ISettingsRepository>(),
            Mock.Of<IClipboardService>(), _merged, feature.Object, _clock);

        // The constructor has loaded and checked the services already.
        viewModel.Services.Should().HaveCount(expectedCount);
        return viewModel;
    }
}
