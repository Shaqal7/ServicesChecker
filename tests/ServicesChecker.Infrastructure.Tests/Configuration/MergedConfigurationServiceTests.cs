using FluentAssertions;
using Moq;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;

namespace ServicesChecker.Infrastructure.Tests.Configuration;

public class MergedConfigurationServiceTests
{
    private readonly AppSettings _settings = new();
    private readonly Mock<IProfileService> _profile = new();
    private readonly Mock<IServiceRepository> _services = new();
    private readonly Mock<ILogFileRepository> _logs = new();
    private readonly Mock<IPackagesConfigRepository> _packages = new();
    private ProfileLoadResult _profileResult = new();

    public MergedConfigurationServiceTests()
    {
        _profile.Setup(p => p.LoadAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _profileResult);
        LocalServices();
        _logs.Setup(s => s.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _packages.Setup(s => s.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PackagesFileContent([], [], []));
    }

    private void LocalServices(params ServiceInfo[] services) =>
        _services.Setup(s => s.GetEntriesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ServicesFileContent(services.Select((s, i) => new ServicesFileEntry(s, i)).ToList(), []));

    private MergedConfigurationService Create()
    {
        var settings = new Mock<ISettingsRepository>();
        settings.Setup(s => s.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _settings);
        return new MergedConfigurationService(settings.Object, _profile.Object, _services.Object, _logs.Object, _packages.Object);
    }

    [Fact]
    public async Task GetAsync_MergesProfileAndLocalLists()
    {
        _profileResult = new ProfileLoadResult
        {
            State = ProfileState.Loaded,
            Content = new ProfileContent { Services = [new ServiceInfo { Name = "Team" }] }
        };
        LocalServices(new ServiceInfo { Name = "Mine" });

        var merged = await Create().GetAsync(true);

        merged.Services.Select(s => s.Origin).Should().Equal(ItemOrigin.Profile, ItemOrigin.Local);
        merged.Profile.State.Should().Be(ProfileState.Loaded);
    }

    [Fact]
    public async Task GetAsync_RelativePackagesRoot_IsUnsetWithProblem()
    {
        _settings.PackagesRoot = @"downloads";

        var merged = await Create().GetAsync();

        merged.PackagesRoot.Should().BeNull();
        merged.Problems.Should().ContainSingle().Which.Entry.Should().Be("packagesRoot");
    }

    [Fact]
    public async Task GetAsync_AbsolutePackagesRoot_IsExposedNormalized()
    {
        var root = Path.Combine(Path.GetTempPath(), "sc_pkgs");
        _settings.PackagesRoot = root + Path.DirectorySeparatorChar;

        var merged = await Create().GetAsync();

        merged.PackagesRoot.Should().Be(Path.GetFullPath(root));
        merged.Problems.Should().BeEmpty();
    }

    [Fact]
    public async Task GetAsync_WithoutRefresh_ReusesLoadedProfile()
    {
        var service = Create();

        await service.GetAsync(true);
        await service.GetAsync(false);
        await service.GetAsync(false);

        _profile.Verify(p => p.LoadAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetAsync_WithRefresh_ReloadsProfileEachTime()
    {
        var service = Create();

        await service.GetAsync(true);
        await service.GetAsync(true);

        _profile.Verify(p => p.LoadAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task GetAsync_UnreadableLocalFile_BecomesProblemAndOthersStillWork()
    {
        _services.Setup(s => s.GetEntriesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new System.Text.Json.JsonException("bad json"));
        _logs.Setup(s => s.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([new LogFileInfo { FilePath = @"D:\a.log" }]);

        var merged = await Create().GetAsync();

        merged.LogFiles.Should().ContainSingle();
        var problem = merged.Problems.Should().ContainSingle().Subject;
        problem.File.Should().Be(ConfigurationFiles.Services);
        problem.Reason.Should().Contain("bad json");
    }

    [Fact]
    public async Task GetAsync_LocalServiceListWithDuplicateAndEmptyNames_ReportsProblems()
    {
        LocalServices(new ServiceInfo { Name = "A" }, new ServiceInfo { Name = "a" }, new ServiceInfo { Name = "" });

        var merged = await Create().GetAsync();

        merged.Services.Should().ContainSingle();
        merged.Problems.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetAsync_PackagesFileProblems_AreIncluded()
    {
        _packages.Setup(s => s.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PackagesFileContent([], [], [new ConfigProblem("packages.json", "packageSources[0]", "bad")]));

        var merged = await Create().GetAsync();

        merged.Problems.Should().ContainSingle().Which.File.Should().Be("packages.json");
    }

    [Fact]
    public async Task GetAsync_ProfileProblems_AreIncluded()
    {
        _profileResult = new ProfileLoadResult
        {
            State = ProfileState.Loaded,
            Content = new ProfileContent(),
            Problems = [new ConfigProblem("p.json", "services[0]", "bad")]
        };

        var merged = await Create().GetAsync(true);

        merged.Problems.Should().ContainSingle().Which.File.Should().Be("p.json");
    }
}
