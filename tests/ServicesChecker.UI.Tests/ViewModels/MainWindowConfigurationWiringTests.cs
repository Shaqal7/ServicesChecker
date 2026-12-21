using FluentAssertions;
using Moq;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.UI.Tests.TestDoubles;
using ServicesChecker.UI.ViewModels;

namespace ServicesChecker.UI.Tests.ViewModels;

/// <summary>A saved Docker mode reaches the Services and Statistics tabs without a restart (SC-1 T7, AC9).</summary>
public class MainWindowConfigurationWiringTests
{
    [Fact]
    public async Task SavingSettings_RefreshesTheDockerStateOfTheOtherTabs()
    {
        var settings = new AppSettings { DockerMode = DockerMode.Enabled };
        var settingsRepository = new Mock<ISettingsRepository>();
        settingsRepository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => settings);

        var state = new DockerFeatureState(DockerMode.Enabled, true, DockerAvailability.Running);
        var feature = new Mock<IDockerFeatureService>();
        feature.Setup(x => x.GetStateAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => state);

        var serviceRepository = new Mock<IServiceRepository>();
        serviceRepository.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<ServiceInfo>());
        var logRepository = new Mock<ILogFileRepository>();
        logRepository.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<LogFileInfo>());
        var containers = new Mock<IDockerContainerManager>();
        containers.Setup(x => x.GetContainersAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<ContainerInfo>());
        var storage = new Mock<IDockerStorageService>();
        storage.Setup(x => x.GetStorageInfoAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new DockerStorageInfo());
        var updates = new Mock<IUpdateService>();
        updates.Setup(x => x.GetCurrentVersion()).Returns("dev");

        var merged = new FakeMergedConfiguration(serviceRepository.Object, logRepository.Object);
        var services = new ServicesTabViewModel(serviceRepository.Object, Mock.Of<IWindowsServiceManager>(),
            Mock.Of<IRestEndpointChecker>(), containers.Object, settingsRepository.Object, Mock.Of<IClipboardService>(),
            merged, feature.Object);
        var configuration = new ConfigurationTabViewModel(logRepository.Object, Mock.Of<IFileSystemService>(),
            merged, settingsRepository.Object, Mock.Of<IEnvironmentVariables>());
        var statistics = new StatisticsTabViewModel(storage.Object, feature.Object);
        var main = new MainWindowViewModel(services, configuration, statistics, settingsRepository.Object, updates.Object);
        main.Should().NotBeNull();
        await Wait.UntilAsync(() => services.IsDockerVisible && statistics.IsDockerSectionVisible && !services.IsBusy && !configuration.IsBusy);

        state = new DockerFeatureState(DockerMode.Disabled, false, null);
        configuration.SelectedDockerMode = DockerMode.Disabled;
        await configuration.SaveSettingsCommand.ExecuteAsync(null);

        await Wait.UntilAsync(() => !services.IsDockerVisible);
        await Wait.UntilAsync(() => !statistics.IsDockerSectionVisible && !statistics.IsBusy);

        services.Containers.Should().BeEmpty();
        settings.DockerMode.Should().Be(DockerMode.Disabled);
    }
}
