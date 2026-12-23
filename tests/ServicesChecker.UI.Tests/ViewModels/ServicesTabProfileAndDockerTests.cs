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

/// <summary>Profile-marked services and optional Docker in the Services tab (SC-1 T7).</summary>
public class ServicesTabProfileAndDockerTests
{
    private readonly Mock<IServiceRepository> _services = new();
    private readonly Mock<IWindowsServiceManager> _windowsServices = new();
    private readonly Mock<IDockerContainerManager> _containers = new();
    private readonly Mock<ISettingsRepository> _settings = new();
    private readonly Mock<IDockerFeatureService> _dockerFeature = new();
    private readonly List<ServiceInfo> _localServices = [];
    private readonly FakeMergedConfiguration _merged;
    private DockerFeatureState _dockerState = new(DockerMode.Enabled, true, DockerAvailability.Running);

    public ServicesTabProfileAndDockerTests()
    {
        _services.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _localServices.ToList());
        _services.Setup(x => x.RemoveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, CancellationToken>((n, _) => _localServices.RemoveAll(s => s.Name == n))
            .Returns(Task.CompletedTask);
        _windowsServices.Setup(x => x.ServiceExistsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _containers.Setup(x => x.GetContainersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ContainerInfo> { new() { Id = "c1", Name = "web", IsRunning = true } });
        _settings.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        _dockerFeature.Setup(x => x.GetStateAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _dockerState);
        _merged = new FakeMergedConfiguration(_services.Object);
    }

    private async Task<ServicesTabViewModel> CreateAsync(IMergedConfigurationService? merged = null)
    {
        var viewModel = new ServicesTabViewModel(
            _services.Object, _windowsServices.Object, Mock.Of<IRestEndpointChecker>(), _containers.Object,
            _settings.Object, Mock.Of<IClipboardService>(), merged ?? _merged, _dockerFeature.Object);
        await Wait.UntilAsync(() => !viewModel.IsBusy && _dockerFeature.Invocations.Count > 0);
        return viewModel;
    }

    [Fact]
    public async Task ProfileService_IsMarkedAndCannotBeRemoved()
    {
        _merged.ProfileServices.Add(new ServiceInfo { Name = "App A" });
        var viewModel = await CreateAsync();
        var item = viewModel.Services.Single();
        item.Origin.Should().Be(ItemOrigin.Profile);
        item.IsFromProfile.Should().BeTrue();
        item.OriginText.Should().Be(Strings.OriginProfile);

        await viewModel.RemoveServiceCommand.ExecuteAsync(item);

        _services.Verify(x => x.RemoveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        viewModel.Services.Should().ContainSingle();
        viewModel.ErrorMessage.Should().Contain("App A");
    }

    [Fact]
    public async Task LocalServiceWithTheNameOfAProfileService_IsShownAsAnOverride()
    {
        _merged.ProfileServices.Add(new ServiceInfo { Name = "App A" });
        _localServices.Add(new ServiceInfo { Name = "app a" });

        var viewModel = await CreateAsync();

        viewModel.Services.Should().ContainSingle().Which.Origin.Should().Be(ItemOrigin.LocalOverride);
    }

    [Fact]
    public async Task RemovingAnOverride_ShowsTheProfileServiceAgain()
    {
        _merged.ProfileServices.Add(new ServiceInfo { Name = "App A" });
        _localServices.Add(new ServiceInfo { Name = "App A" });
        var viewModel = await CreateAsync();

        await viewModel.RemoveServiceCommand.ExecuteAsync(viewModel.Services.Single());

        viewModel.Services.Should().ContainSingle().Which.Origin.Should().Be(ItemOrigin.Profile);
    }

    [Fact]
    public async Task AddingAServiceWithTheNameOfAProfileService_CreatesAnOverride()
    {
        _merged.ProfileServices.Add(new ServiceInfo { Name = "App A" });
        var viewModel = await CreateAsync();

        viewModel.NewServiceName = "App A";
        await viewModel.AddServiceCommand.ExecuteAsync(null);

        _services.Verify(x => x.AddAsync(It.Is<ServiceInfo>(s => s.Name == "App A"), It.IsAny<CancellationToken>()), Times.Once);
        viewModel.Services.Should().ContainSingle().Which.Origin.Should().Be(ItemOrigin.LocalOverride);
    }

    [Fact]
    public async Task StatusesWrittenToServicesJson_NeverContainProfileServices()
    {
        _merged.ProfileServices.Add(new ServiceInfo { Name = "Profile App" });
        _localServices.Add(new ServiceInfo { Name = "Local App" });
        _windowsServices.Setup(x => x.GetStatusAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceStatus.Running);
        List<ServiceInfo>? saved = null;
        _services.Setup(x => x.SaveAllAsync(It.IsAny<IEnumerable<ServiceInfo>>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<ServiceInfo>, CancellationToken>((l, _) => saved = l.ToList()).Returns(Task.CompletedTask);

        await CreateAsync();
        await Wait.UntilAsync(() => saved is not null);

        saved!.Select(s => s.Name).Should().Equal("Local App");
        saved!.Single().Status.Should().Be(ServiceStatus.Running);
    }

    [Fact]
    public async Task UnreadableServicesFile_IsReportedAndNotOverwrittenWithAPartialList()
    {
        var merged = new Mock<IMergedConfigurationService>();
        merged.Setup(x => x.GetAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MergedConfiguration
        {
            Services = [new ConfigItem<ServiceInfo>(new ServiceInfo { Name = "Profile App" }, ItemOrigin.Profile)],
            Problems = [new ConfigProblem(ConfigurationFiles.Services, ConfigProblem.WholeFileEntry, "cannot read the file: corrupt")]
        });
        _services.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new System.Text.Json.JsonException("corrupt"));

        var viewModel = await CreateAsync(merged.Object);

        viewModel.ErrorMessage.Should().Contain("corrupt");
        viewModel.Services.Should().ContainSingle().Which.Name.Should().Be("Profile App");
        _services.Verify(x => x.SaveAllAsync(It.IsAny<IEnumerable<ServiceInfo>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task DockerDisabled_HidesDockerAndNeverAsksTheContainerManager()
    {
        _dockerState = new DockerFeatureState(DockerMode.Disabled, false, null);

        var viewModel = await CreateAsync();

        viewModel.IsDockerVisible.Should().BeFalse();
        viewModel.Containers.Should().BeEmpty();
        _containers.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DockerInstalledButNotRunning_ShowsAMessageInsteadOfAnEmptyList()
    {
        _dockerState = new DockerFeatureState(DockerMode.Enabled, true, DockerAvailability.NotRunning);

        var viewModel = await CreateAsync();

        viewModel.IsDockerVisible.Should().BeTrue();
        viewModel.DockerMessage.Should().Be(Strings.DockerNotRunning);
        viewModel.Containers.Should().BeEmpty();
        _containers.Verify(x => x.GetContainersAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task DockerEnabledButNotInstalled_ShowsTheNotInstalledMessage()
    {
        _dockerState = new DockerFeatureState(DockerMode.Enabled, true, DockerAvailability.NotInstalled);

        var viewModel = await CreateAsync();

        viewModel.DockerMessage.Should().Be(Strings.DockerNotInstalled);
    }

    [Fact]
    public async Task DockerRunning_ListsContainersWithoutAMessage()
    {
        var viewModel = await CreateAsync();
        await Wait.UntilAsync(() => viewModel.Containers.Count == 1);

        viewModel.DockerMessage.Should().BeNull();
        viewModel.IsDockerVisible.Should().BeTrue();
    }

    [Fact]
    public async Task ContainerListFailing_ShowsAMessageInsteadOfSwallowingTheError()
    {
        _containers.Setup(x => x.GetContainersAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("pipe broke"));

        var viewModel = await CreateAsync();
        await Wait.UntilAsync(() => viewModel.DockerMessage is not null);

        viewModel.DockerMessage.Should().Contain("pipe broke");
    }

    [Fact]
    public async Task ChangingTheDockerMode_TakesEffectOnReloadWithoutRestart()
    {
        var viewModel = await CreateAsync();
        await Wait.UntilAsync(() => viewModel.Containers.Count == 1);

        _dockerState = new DockerFeatureState(DockerMode.Disabled, false, null);
        await viewModel.LoadContainersCommand.ExecuteAsync(null);

        viewModel.IsDockerVisible.Should().BeFalse();
        viewModel.Containers.Should().BeEmpty();

        _dockerState = new DockerFeatureState(DockerMode.Enabled, true, DockerAvailability.Running);
        await viewModel.LoadContainersCommand.ExecuteAsync(null);

        viewModel.IsDockerVisible.Should().BeTrue();
        viewModel.Containers.Should().HaveCount(1);
    }
}
