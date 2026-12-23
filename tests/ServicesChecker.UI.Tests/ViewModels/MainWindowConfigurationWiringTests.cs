using FluentAssertions;
using Moq;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.UI.Resources;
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
        var packages = new PackagesTabHarness();
        var packagesTab = await packages.CreateAsync();
        var main = new MainWindowViewModel(
            services, configuration, statistics, packagesTab, settingsRepository.Object, updates.Object,
            TimeProvider.System);
        main.Should().NotBeNull();
        await Wait.UntilAsync(() => services.IsDockerVisible && statistics.IsDockerSectionVisible && !services.IsBusy && !configuration.IsBusy);

        state = new DockerFeatureState(DockerMode.Disabled, false, null);
        configuration.SelectedDockerMode = DockerMode.Disabled;
        await configuration.SaveSettingsCommand.ExecuteAsync(null);

        await Wait.UntilAsync(() => !services.IsDockerVisible);
        await Wait.UntilAsync(() => !statistics.IsDockerSectionVisible && !statistics.IsBusy);

        packages.Sources.Add(new ConfigItem<PackageSource>(new PackageSource { Name = "App A" }, ItemOrigin.Profile));
        await configuration.RefreshProfileCommand.ExecuteAsync(null);
        await Wait.UntilAsync(() => packagesTab.Sources.Count == 1);

        services.Containers.Should().BeEmpty();
        settings.DockerMode.Should().Be(DockerMode.Disabled);
    }

    [Fact]
    public async Task SelectingThePackagesTab_ReloadsIt()
    {
        var packages = new PackagesTabHarness();
        var main = await CreateWithMockedTabsAsync(packages, new Mock<IUpdateService>());

        packages.Sources.Add(new ConfigItem<PackageSource>(new PackageSource { Name = "App A" }, ItemOrigin.Local));
        main.SelectedTabIndex = MainWindowViewModel.PackagesTabIndex;

        await Wait.UntilAsync(() => main.PackagesTab.Sources.Count == 1);
    }

    [Fact]
    public async Task Update_WhileAPackageOperationRuns_IsNotApplied()
    {
        var packages = new PackagesTabHarness().WithSource("App A");
        var gate = new TaskCompletionSource<PackageFetchResult>();
        packages.Fetch.Setup(x => x.FetchAsync("App A", false, It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()))
            .Returns(gate.Task);
        var updates = new Mock<IUpdateService>();
        updates.Setup(x => x.DownloadUpdateAsync(It.IsAny<UpdateInfo>(), It.IsAny<IProgress<double>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(@"D:\staging");
        var main = await CreateWithMockedTabsAsync(packages, updates);
        var fetch = main.PackagesTab.Sources.Single().FetchCommand.ExecuteAsync(null);
        main.AvailableUpdate = new UpdateInfo();

        await main.DownloadAndApplyUpdateCommand.ExecuteAsync(null);

        updates.Verify(x => x.ApplyUpdateAndRestart(It.IsAny<string>()), Times.Never);
        main.IsUpdateAvailable.Should().BeTrue();
        main.UpdateStatusMessage.Should().Be(Strings.UpdateBlockedByOperation);

        gate.SetResult(new PackageFetchResult(PackagesTabHarness.Report(PackageFetchCodes.Operation, "App A"), null, null, null));
        await fetch;
    }

    private static async Task<MainWindowViewModel> CreateWithMockedTabsAsync(PackagesTabHarness packages, Mock<IUpdateService> updates)
    {
        var settings = new Mock<ISettingsRepository>();
        settings.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        updates.Setup(x => x.GetCurrentVersion()).Returns("dev");
        var services = new Mock<ServicesTabViewModel>(
            Mock.Of<IServiceRepository>(), Mock.Of<IWindowsServiceManager>(), Mock.Of<IRestEndpointChecker>(),
            Mock.Of<IDockerContainerManager>(), settings.Object, Mock.Of<IClipboardService>(),
            Mock.Of<IMergedConfigurationService>(), Mock.Of<IDockerFeatureService>(), TimeProvider.System);
        var configuration = new Mock<ConfigurationTabViewModel>(
            Mock.Of<ILogFileRepository>(), Mock.Of<IFileSystemService>(), Mock.Of<IMergedConfigurationService>(),
            settings.Object, Mock.Of<IEnvironmentVariables>(), TimeProvider.System);
        var statistics = new Mock<StatisticsTabViewModel>(Mock.Of<IDockerStorageService>(), Mock.Of<IDockerFeatureService>(), TimeProvider.System);
        return new MainWindowViewModel(
            services.Object, configuration.Object, statistics.Object, await packages.CreateAsync(), settings.Object, updates.Object,
            TimeProvider.System);
    }
}
