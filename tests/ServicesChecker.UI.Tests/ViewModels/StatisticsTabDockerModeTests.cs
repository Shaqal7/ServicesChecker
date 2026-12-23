using FluentAssertions;
using Moq;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.UI.ViewModels;

namespace ServicesChecker.UI.Tests.ViewModels;

public class StatisticsTabDockerModeTests
{
    private readonly Mock<IDockerStorageService> _storage = new();
    private readonly Mock<IDockerFeatureService> _feature = new();

    public StatisticsTabDockerModeTests()
    {
        _storage.Setup(x => x.GetStorageInfoAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DockerStorageInfo { IsDockerInstalled = true });
    }

    [Fact]
    public async Task Refresh_DockerDisabled_HidesTheDockerSectionAndReadsNothing()
    {
        _feature.Setup(x => x.GetStateAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DockerFeatureState(DockerMode.Disabled, false, null));
        var viewModel = new StatisticsTabViewModel(_storage.Object, _feature.Object);

        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.IsDockerSectionVisible.Should().BeFalse();
        _storage.Verify(x => x.GetStorageInfoAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Refresh_DockerVisible_ShowsTheSectionAndReadsStorage()
    {
        _feature.Setup(x => x.GetStateAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DockerFeatureState(DockerMode.Auto, true, DockerAvailability.Running));
        var viewModel = new StatisticsTabViewModel(_storage.Object, _feature.Object);

        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.IsDockerSectionVisible.Should().BeTrue();
        viewModel.IsDockerInstalled.Should().BeTrue();
    }

    [Fact]
    public async Task Refresh_ModeSwitchedToDisabled_HidesTheSectionWithoutRestart()
    {
        var state = new DockerFeatureState(DockerMode.Enabled, true, DockerAvailability.Running);
        _feature.Setup(x => x.GetStateAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => state);
        var viewModel = new StatisticsTabViewModel(_storage.Object, _feature.Object);
        await viewModel.RefreshCommand.ExecuteAsync(null);
        viewModel.IsDockerSectionVisible.Should().BeTrue();

        state = new DockerFeatureState(DockerMode.Disabled, false, null);
        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.IsDockerSectionVisible.Should().BeFalse();
    }
}
