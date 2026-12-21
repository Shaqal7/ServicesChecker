using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.DependencyInjection;
using ServicesChecker.Infrastructure.Services;

namespace ServicesChecker.Infrastructure.Tests.Services;

public class DockerFeatureServiceTests
{
    private readonly FakeDockerRunner _runner = new();
    private readonly AppSettings _settings = new();
    private readonly DockerFeatureService _service;

    public DockerFeatureServiceTests()
    {
        var repository = new Mock<ISettingsRepository>();
        repository.Setup(r => r.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _settings);
        _service = new DockerFeatureService(repository.Object, new DockerContainerManager(_runner));
    }

    [Fact]
    public async Task GetStateAsync_Disabled_StartsNoDockerProcessAndHidesDocker()
    {
        _settings.DockerMode = DockerMode.Disabled;
        _runner.CommandExists = true;

        var state = await _service.GetStateAsync();

        state.IsVisible.Should().BeFalse();
        state.Availability.Should().BeNull();
        _runner.RunCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task GetStateAsync_AutoWithoutDockerCommand_HidesDockerAndStartsNoProcess()
    {
        _settings.DockerMode = DockerMode.Auto;
        _runner.CommandExists = false;

        var state = await _service.GetStateAsync();

        state.IsVisible.Should().BeFalse();
        state.Availability.Should().Be(DockerAvailability.NotInstalled);
        _runner.RunCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task GetStateAsync_AutoWithDockerAndStoppedDaemon_ShowsDockerAsNotRunning()
    {
        _settings.DockerMode = DockerMode.Auto;
        _runner.CommandExists = true;
        _runner.ExitCode = 1;

        var state = await _service.GetStateAsync();

        state.IsVisible.Should().BeTrue();
        state.Availability.Should().Be(DockerAvailability.NotRunning);
    }

    [Fact]
    public async Task GetStateAsync_EnabledWithoutDockerCommand_ShowsDockerAsNotInstalled()
    {
        _settings.DockerMode = DockerMode.Enabled;
        _runner.CommandExists = false;

        var state = await _service.GetStateAsync();

        state.IsVisible.Should().BeTrue();
        state.Availability.Should().Be(DockerAvailability.NotInstalled);
    }

    [Fact]
    public async Task GetStateAsync_EnabledWithRunningDaemon_ReportsRunning()
    {
        _settings.DockerMode = DockerMode.Enabled;
        _runner.CommandExists = true;
        _runner.ExitCode = 0;

        var state = await _service.GetStateAsync();

        state.IsVisible.Should().BeTrue();
        state.Availability.Should().Be(DockerAvailability.Running);
    }

    [Fact]
    public async Task GetStateAsync_ModeChangedBetweenCalls_TakesEffectWithoutRestart()
    {
        _settings.DockerMode = DockerMode.Enabled;
        _runner.CommandExists = true;
        (await _service.GetStateAsync()).IsVisible.Should().BeTrue();
        _runner.RunCalls.Clear();

        _settings.DockerMode = DockerMode.Disabled;
        var state = await _service.GetStateAsync();

        state.IsVisible.Should().BeFalse();
        _runner.RunCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task GetStateAsync_UnreadableSettings_FallsBackToAuto()
    {
        var repository = new Mock<ISettingsRepository>();
        repository.Setup(r => r.GetAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new System.Text.Json.JsonException("bad"));
        _runner.CommandExists = false;
        var service = new DockerFeatureService(repository.Object, new DockerContainerManager(_runner));

        var state = await service.GetStateAsync();

        state.Mode.Should().Be(DockerMode.Auto);
        state.IsVisible.Should().BeFalse();
    }

    [Fact]
    public async Task GetContainersAsync_WithoutDockerCommand_ReturnsEmptyWithoutStartingAProcess()
    {
        _runner.CommandExists = false;
        var manager = new DockerContainerManager(_runner);

        var containers = await manager.GetContainersAsync();

        containers.Should().BeEmpty();
        _runner.RunCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task GetContainersAsync_ParsesJsonLinesAndSkipsMalformedOnes()
    {
        _runner.CommandExists = true;
        _runner.ExitCode = 0;
        _runner.Output = "{\"ID\":\"a1\",\"Names\":\"web\",\"Image\":\"img\",\"Status\":\"Up 2 hours\"}\nnot json\n{\"ID\":\"b2\"}\n";
        var manager = new DockerContainerManager(_runner);

        var containers = await manager.GetContainersAsync();

        containers.Should().ContainSingle();
        containers[0].Name.Should().Be("web");
        containers[0].IsRunning.Should().BeTrue();
    }

    [Fact]
    public void AddInfrastructure_RegistersTheDockerFeatureAndItsCommandRunner()
    {
        var services = new ServiceCollection();
        services.AddInfrastructure();
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IDockerFeatureService>().Should().BeOfType<DockerFeatureService>();
        provider.GetRequiredService<IDockerCommandRunner>().Should().BeOfType<DockerCommandRunner>();
        provider.GetRequiredService<IDockerContainerManager>().Should().BeOfType<DockerContainerManager>();
    }

    private sealed class FakeDockerRunner : IDockerCommandRunner
    {
        public bool CommandExists { get; set; }
        public int? ExitCode { get; set; } = 0;
        public string Output { get; set; } = string.Empty;
        public List<string> RunCalls { get; } = [];

        public bool IsCommandAvailable() => CommandExists;

        public Task<DockerCommandResult> RunAsync(string arguments, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            RunCalls.Add(arguments);
            return Task.FromResult(new DockerCommandResult(ExitCode, Output));
        }
    }
}
