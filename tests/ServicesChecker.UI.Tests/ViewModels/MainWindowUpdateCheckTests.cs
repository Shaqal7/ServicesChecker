using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.UI.ViewModels;

namespace ServicesChecker.UI.Tests.ViewModels;

public class MainWindowUpdateCheckTests
{
    // Written out rather than read from the view model, so that a changed interval fails the tests.
    private static readonly TimeSpan Interval = TimeSpan.FromHours(4);
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(1);

    private readonly FakeTimeProvider _time = new();
    private readonly Mock<IUpdateService> _updates = new();
    private readonly SemaphoreSlim _checked = new(0);
    private int _checkCount;

    public MainWindowUpdateCheckTests()
    {
        _updates.Setup(x => x.GetCurrentVersion()).Returns("dev");
        _updates.Setup(x => x.CheckForUpdateAsync(It.IsAny<CancellationToken>()))
            .Callback(OnCheck)
            .ReturnsAsync((UpdateInfo?)null);
    }

    [Fact]
    public async Task UpdateCheck_AtStartup_RunsExactlyOnce()
    {
        CreateViewModel();

        await ExpectCheckAsync();
        await ExpectNoCheckAsync();
        _checkCount.Should().Be(1);
    }

    [Fact]
    public async Task UpdateCheck_AfterStartup_RepeatsEveryFourHours()
    {
        CreateViewModel();
        await ExpectCheckAsync();

        await ExpectCheckEveryIntervalAsync();
    }

    // The start-up check runs outside the periodic loop, so each of the two is made to fail.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task UpdateCheck_WhenOneFails_TheNextRunsOnlyAfterTheInterval(int failingCheck)
    {
        _updates.Setup(x => x.CheckForUpdateAsync(It.IsAny<CancellationToken>()))
            .Callback(OnCheck)
            .Returns(() => _checkCount == failingCheck
                ? Task.FromException<UpdateInfo?>(new HttpRequestException("rate limit exceeded"))
                : Task.FromResult<UpdateInfo?>(null));

        CreateViewModel();
        await ExpectCheckAsync();

        await ExpectCheckEveryIntervalAsync();
    }

    [Fact]
    public async Task UpdateCheck_AfterCleanup_NoLongerRuns()
    {
        var viewModel = CreateViewModel();
        await ExpectCheckAsync();

        viewModel.Cleanup();
        _time.Advance(Interval);

        await ExpectNoCheckAsync();
        _checkCount.Should().Be(1);
    }

    private async Task ExpectCheckEveryIntervalAsync()
    {
        _time.Advance(Interval - Tick);
        await ExpectNoCheckAsync();
        _checkCount.Should().Be(1);

        _time.Advance(Tick);
        await ExpectCheckAsync();
        _checkCount.Should().Be(2);

        _time.Advance(Interval - Tick);
        await ExpectNoCheckAsync();
        _checkCount.Should().Be(2);

        _time.Advance(Tick);
        await ExpectCheckAsync();
        _checkCount.Should().Be(3);
    }

    private void OnCheck()
    {
        Interlocked.Increment(ref _checkCount);
        _checked.Release();
    }

    private async Task ExpectCheckAsync() =>
        (await _checked.WaitAsync(TimeSpan.FromSeconds(5))).Should().BeTrue("an update check was expected");

    // The timer loop resumes on another thread, so an unwanted check gets a short while to show up.
    private async Task ExpectNoCheckAsync() =>
        (await _checked.WaitAsync(TimeSpan.FromMilliseconds(200))).Should().BeFalse("no update check was expected");

    private MainWindowViewModel CreateViewModel()
    {
        var settings = new Mock<ISettingsRepository>();
        settings.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var services = new Mock<ServicesTabViewModel>(
            Mock.Of<IServiceRepository>(), Mock.Of<IWindowsServiceManager>(), Mock.Of<IRestEndpointChecker>(),
            Mock.Of<IDockerContainerManager>(), settings.Object, Mock.Of<IClipboardService>(),
            Mock.Of<IMergedConfigurationService>(), Mock.Of<IDockerFeatureService>(), TimeProvider.System);
        var configuration = new Mock<ConfigurationTabViewModel>(
            Mock.Of<ILogFileRepository>(), Mock.Of<IFileSystemService>(), Mock.Of<IMergedConfigurationService>(),
            settings.Object, Mock.Of<IEnvironmentVariables>(), TimeProvider.System);
        var statistics = new Mock<StatisticsTabViewModel>(Mock.Of<IDockerStorageService>(), Mock.Of<IDockerFeatureService>(), TimeProvider.System);
        var packages = new PackagesTabViewModel(
            Mock.Of<IMergedConfigurationService>(), Mock.Of<IPackageFetchService>(), Mock.Of<IDeploymentService>());
        return new MainWindowViewModel(
            services.Object, configuration.Object, statistics.Object, packages, settings.Object, _updates.Object, _time);
    }
}
