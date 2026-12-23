using FluentAssertions;
using Moq;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.UI.Tests.TestDoubles;
using ServicesChecker.UI.ViewModels;

namespace ServicesChecker.UI.Tests.ViewModels;

/// <summary>
/// The statuses written back to <c>services.json</c> after a refresh, while the user adds or removes a service:
/// the write reads the file, waits, and writes it back.
/// </summary>
public class ServicesTabPersistStatusesTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan HangGuard = TimeSpan.FromSeconds(30);

    private readonly AutoRefreshClock _clock = new();
    private readonly Mock<IServiceRepository> _repository = new();
    private readonly List<ServiceInfo> _file =
    [
        new ServiceInfo { Name = "http://a/health", Type = ServiceType.RestEndpoint },
        new ServiceInfo { Name = "http://b/health", Type = ServiceType.RestEndpoint }
    ];

    /// <summary>The next read is held until released; it returns the content the file had at the call.</summary>
    private bool _holdNextRead;
    private readonly TaskCompletionSource _readHeld = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _releaseRead = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ServicesTabPersistStatusesTests()
    {
        _repository.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>())).Returns(() =>
        {
            IReadOnlyList<ServiceInfo> content;
            lock (_file) content = _file.Select(Copy).ToList();
            if (!_holdNextRead)
                return Task.FromResult(content);

            _holdNextRead = false;
            _readHeld.SetResult();
            return _releaseRead.Task.ContinueWith(_ => content, TaskScheduler.Default);
        });
        _repository.Setup(x => x.SaveAllAsync(It.IsAny<IEnumerable<ServiceInfo>>(), It.IsAny<CancellationToken>()))
            .Returns((IEnumerable<ServiceInfo> services, CancellationToken _) =>
            {
                lock (_file)
                {
                    var written = services.Select(Copy).ToList();
                    _file.Clear();
                    _file.AddRange(written);
                }
                return Task.CompletedTask;
            });
        _repository.Setup(x => x.RemoveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string name, CancellationToken _) =>
            {
                lock (_file) _file.RemoveAll(s => s.Name == name);
                return Task.CompletedTask;
            });
        _repository.Setup(x => x.AddAsync(It.IsAny<ServiceInfo>(), It.IsAny<CancellationToken>()))
            .Returns((ServiceInfo service, CancellationToken _) =>
            {
                lock (_file) _file.Add(Copy(service));
                return Task.CompletedTask;
            });
    }

    [Fact]
    public async Task RemoveService_WhileStatusesAreWritten_StaysRemovedFromFile()
    {
        var viewModel = Create();
        await HoldNextStatusWriteAsync(viewModel);

        var removing = viewModel.RemoveServiceCommand.ExecuteAsync(viewModel.Services.Single(s => s.Name == "http://b/health"));
        await FinishStatusWriteAsync(viewModel);
        await removing.WaitAsync(HangGuard);

        FileNames().Should().Equal("http://a/health");
        viewModel.Services.Select(s => s.Name).Should().Equal("http://a/health");
    }

    [Fact]
    public async Task AddService_WhileStatusesAreWritten_StaysInFile()
    {
        var viewModel = Create();
        await HoldNextStatusWriteAsync(viewModel);

        viewModel.NewServiceName = "http://c/health";
        viewModel.NewServiceIsRest = true;
        var adding = viewModel.AddServiceCommand.ExecuteAsync(null);
        await FinishStatusWriteAsync(viewModel);
        await adding.WaitAsync(HangGuard);

        FileNames().Should().Equal("http://a/health", "http://b/health", "http://c/health");
        viewModel.ErrorMessage.Should().BeNull();
    }

    /// <summary>Runs one auto-refresh up to the read of the status write, and holds it there.</summary>
    private async Task HoldNextStatusWriteAsync(ServicesTabViewModel viewModel)
    {
        _holdNextRead = true;
        viewModel.StartAutoRefresh();
        await _clock.Timers.ReachedAsync(1);
        _clock.Advance(Interval);
        await _readHeld.Task.WaitAsync(HangGuard);
    }

    private async Task FinishStatusWriteAsync(ServicesTabViewModel viewModel)
    {
        _repository.Invocations.Count(i => i.Method.Name == nameof(IServiceRepository.SaveAllAsync))
            .Should().Be(0, "the status write is still held");
        _releaseRead.SetResult();
        await _clock.Timers.ReachedAsync(2);
        viewModel.StopAutoRefresh();
    }

    private ServicesTabViewModel Create()
    {
        var feature = new Mock<IDockerFeatureService>();
        feature.Setup(x => x.GetStateAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DockerFeatureState(DockerMode.Disabled, false, DockerAvailability.NotInstalled));
        var checker = new Mock<IRestEndpointChecker>();
        checker.Setup(x => x.CheckHealthAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceStatus.Available);

        var viewModel = new ServicesTabViewModel(_repository.Object, Mock.Of<IWindowsServiceManager>(),
            checker.Object, Mock.Of<IDockerContainerManager>(), Mock.Of<ISettingsRepository>(),
            Mock.Of<IClipboardService>(), new FakeMergedConfiguration(_repository.Object), feature.Object, _clock);

        viewModel.Services.Should().HaveCount(2);
        _repository.Invocations.Clear();
        return viewModel;
    }

    private List<string> FileNames()
    {
        lock (_file) return _file.Select(s => s.Name).ToList();
    }

    private static ServiceInfo Copy(ServiceInfo s) => new()
    {
        Name = s.Name,
        Type = s.Type,
        Status = s.Status,
        Version = s.Version,
        ErrorMessage = s.ErrorMessage,
        IsConnectingToDb = s.IsConnectingToDb,
        LastChecked = s.LastChecked
    };
}
