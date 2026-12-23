using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.DependencyInjection;
using ServicesChecker.Infrastructure.Services;
using ServicesChecker.UI.Resources;
using ServicesChecker.UI.Tests.TestDoubles;
using ServicesChecker.UI.ViewModels;

namespace ServicesChecker.UI.Tests.Scenarios;

/// <summary>
/// Scenarios of the SC-1 plan in the view models over the application's own service registration and real
/// configuration files in a temporary directory. Test doubles: Windows services, the environment variables
/// and the <c>docker</c> command.
/// </summary>
public class ScenarioUiTests : IDisposable
{
    private readonly string _appDirectory = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), $"sc_ui_{Guid.NewGuid():N}")).FullName;
    private readonly Mock<IWindowsServiceManager> _windowsServices = new();
    private readonly Mock<IEnvironmentVariables> _environment = new();
    private readonly RecordingDockerRunner _docker = new();
    private readonly List<ServiceProvider> _providers = [];

    public ScenarioUiTests()
    {
        _windowsServices.Setup(x => x.GetStatusAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceStatus.Stopped);
        _windowsServices.Setup(x => x.ServiceExistsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
    }

    public void Dispose()
    {
        foreach (var provider in _providers)
            provider.Dispose();

        // A view model may still be reading a file it loads from its constructor.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(_appDirectory, recursive: true);
                return;
            }
            catch (Exception ex) when (attempt < 20 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }

    [Fact]
    public async Task S1_ProfileSetInTheField_AllFourListsAreMergedWithTheirOrigin()
    {
        var profile = WriteProfile("team.json", "Profile");
        Write("settings.json", new { profilePath = profile, packagesRoot = Path.Combine(_appDirectory, "work") });
        Write("services.json", new[] { new { name = "Local Svc", type = 0 } });
        Write("logfiles.json", new[] { new { filePath = Path.Combine(_appDirectory, "local.log"), fileName = "local.log" } });
        Write("packages.json", new
        {
            packageSources = new[] { Source("Local Source") },
            deployments = new[] { Deployment("Local Deployment", "Profile Source") }
        });
        var provider = Compose();

        var services = ServicesTab(provider);
        var configuration = ConfigurationTab(provider);
        var packages = PackagesTab(provider);
        await Wait.UntilAsync(() => services.Services.Count == 2 && configuration.LogFiles.Count == 2 && packages.HasLoaded);

        services.Services.Select(s => (s.Name, s.Origin)).Should().BeEquivalentTo(
            [("Profile Svc", ItemOrigin.Profile), ("Local Svc", ItemOrigin.Local)]);
        configuration.LogFiles.Select(f => (f.FileName, f.Origin)).Should().BeEquivalentTo(
            [("Profile.log", ItemOrigin.Profile), ("local.log", ItemOrigin.Local)]);
        packages.Sources.Select(s => (s.Name, s.OriginText)).Should().BeEquivalentTo(
            [("Profile Source", Strings.OriginProfile), ("Local Source", Strings.OriginLocal)]);
        packages.Deployments.Select(d => (d.Name, d.OriginText)).Should().BeEquivalentTo(
            [("Profile Deployment", Strings.OriginProfile), ("Local Deployment", Strings.OriginLocal)]);
    }

    [Fact]
    public async Task S2_FieldAndVariableBothSet_TheVariableWinsAndTheScreenShowsIt()
    {
        var fromField = WriteProfile("field.json", "Field");
        var fromVariable = WriteProfile("variable.json", "Variable");
        Write("settings.json", new { profilePath = fromField });
        _environment.Setup(x => x.Get("SERVICESCHECKER_PROFILE")).Returns(fromVariable);
        var provider = Compose();

        var configuration = ConfigurationTab(provider);
        await Wait.UntilAsync(() => configuration.LogFiles.Count == 1 && configuration.ProfileStatusText.Length > 0);

        configuration.IsProfilePathEditable.Should().BeFalse();
        configuration.ProfilePathInput.Should().Be(fromVariable);
        configuration.ProfilePathNote.Should().Contain("SERVICESCHECKER_PROFILE");
        configuration.ProfileStatusText.Should().Contain(fromVariable);
        configuration.LogFiles.Single().FileName.Should().Be("Variable.log");
    }

    [Fact]
    public async Task S6_SettingsFileFromBeforeTheChange_GetsDefaultsAndKeepsItsOldFieldsWhenSaved()
    {
        File.WriteAllText(Path.Combine(_appDirectory, "settings.json"),
            """{"theme":2,"serviceRefreshIntervalSeconds":9,"selectedContainerId":"abc"}""");
        var provider = Compose();
        var configuration = ConfigurationTab(provider);
        await Wait.UntilAsync(() => configuration.ProfileStatusText.Length > 0);

        configuration.ProfilePathInput.Should().BeEmpty();
        configuration.PackagesRootInput.Should().BeEmpty();
        configuration.SelectedDockerMode.Should().Be(DockerMode.Auto);
        configuration.ErrorMessage.Should().BeNull();

        configuration.PackagesRootInput = Path.Combine(_appDirectory, "work");
        await configuration.SaveSettingsCommand.ExecuteAsync(null);

        using var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(_appDirectory, "settings.json")));
        var root = saved.RootElement;
        root.GetProperty("theme").GetInt32().Should().Be(2);
        root.TryGetProperty("serviceRefreshIntervalSeconds", out _).Should().BeFalse("no setting reads a refresh interval any more");
        root.GetProperty("selectedContainerId").GetString().Should().Be("abc");
        root.GetProperty("packagesRoot").GetString().Should().Be(Path.Combine(_appDirectory, "work"));
        root.GetProperty("dockerMode").GetString().Should().Be("auto");
    }

    [Theory]
    [InlineData("disabled", true)]
    [InlineData("auto", false)]
    public async Task S31_DockerSwitchedOffOrMissing_HidesDockerAndStartsNoDockerCommand(string mode, bool installed)
    {
        Write("settings.json", new { dockerMode = mode });
        _docker.CommandExists = installed;
        var provider = Compose();

        var services = ServicesTab(provider);
        var statistics = new StatisticsTabViewModel(
            provider.GetRequiredService<IDockerStorageService>(), provider.GetRequiredService<IDockerFeatureService>());
        await statistics.RefreshCommand.ExecuteAsync(null);
        await services.LoadServicesCommand.ExecuteAsync(null);
        await services.LoadContainersCommand.ExecuteAsync(null);

        services.IsDockerVisible.Should().BeFalse();
        services.DockerMessage.Should().BeNull();
        services.Containers.Should().BeEmpty();
        statistics.IsDockerSectionVisible.Should().BeFalse();
        _docker.Calls.Should().BeEmpty();
    }

    [Theory]
    [InlineData("enabled")]
    [InlineData("auto")]
    public async Task S31_DockerDaemonNotRunning_ShowsAMessageInsteadOfAnEmptyList(string mode)
    {
        Write("settings.json", new { dockerMode = mode });
        _docker.CommandExists = true;
        var provider = Compose();

        var services = ServicesTab(provider);
        await services.LoadContainersCommand.ExecuteAsync(null);

        services.IsDockerVisible.Should().BeTrue();
        services.DockerMessage.Should().Be(Strings.DockerNotRunning);
        services.Containers.Should().BeEmpty();
    }

    private string WriteProfile(string fileName, string prefix)
    {
        var path = Path.Combine(_appDirectory, fileName);
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            services = new[] { new { name = prefix + " Svc" } },
            logFiles = new[] { new { filePath = Path.Combine(_appDirectory, prefix + ".log"), fileName = prefix + ".log" } },
            packageSources = new[] { Source(prefix + " Source") },
            deployments = new[] { Deployment(prefix + " Deployment", prefix + " Source") }
        }));
        return path;
    }

    private object Source(string name) => new
    {
        name,
        source = Path.Combine(_appDirectory, "builds"),
        pick = "newestFolder",
        action = "copy",
        target = name.Replace(" ", string.Empty)
    };

    private object Deployment(string name, string from) => new { name, from, installDir = _appDirectory };

    private void Write(string fileName, object content) =>
        File.WriteAllText(Path.Combine(_appDirectory, fileName), JsonSerializer.Serialize(content));

    private ServiceProvider Compose()
    {
        var fileSystem = new Mock<IFileSystemService>();
        var real = new FileSystemService();
        fileSystem.Setup(x => x.GetAppDirectory()).Returns(_appDirectory);
        fileSystem.Setup(x => x.FileExists(It.IsAny<string>())).Returns<string>(real.FileExists);
        fileSystem.Setup(x => x.GetFileSize(It.IsAny<string>())).Returns<string>(real.GetFileSize);
        fileSystem.Setup(x => x.GetLastModified(It.IsAny<string>())).Returns<string>(real.GetLastModified);
        fileSystem.Setup(x => x.ReadAllTextAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, CancellationToken>(real.ReadAllTextAsync);
        fileSystem.Setup(x => x.WriteAllTextAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, CancellationToken>(real.WriteAllTextAsync);

        var services = new ServiceCollection().AddInfrastructure();
        services.Replace(ServiceDescriptor.Singleton(fileSystem.Object));
        services.Replace(ServiceDescriptor.Singleton(_windowsServices.Object));
        services.Replace(ServiceDescriptor.Singleton(_environment.Object));
        services.Replace(ServiceDescriptor.Singleton<IDockerCommandRunner>(_docker));
        var provider = services.BuildServiceProvider();
        _providers.Add(provider);
        return provider;
    }

    private static ServicesTabViewModel ServicesTab(IServiceProvider provider) =>
        ActivatorUtilities.CreateInstance<ServicesTabViewModel>(provider, Mock.Of<IClipboardService>());

    private static ConfigurationTabViewModel ConfigurationTab(IServiceProvider provider) =>
        ActivatorUtilities.CreateInstance<ConfigurationTabViewModel>(provider);

    private static PackagesTabViewModel PackagesTab(IServiceProvider provider) =>
        ActivatorUtilities.CreateInstance<PackagesTabViewModel>(provider);

    /// <summary>The <c>docker</c> command: records every start and answers like a stopped daemon.</summary>
    private sealed class RecordingDockerRunner : IDockerCommandRunner
    {
        private readonly List<string> _calls = [];

        public bool CommandExists { get; set; }

        public IReadOnlyList<string> Calls
        {
            get
            {
                lock (_calls)
                    return [.. _calls];
            }
        }

        public bool IsCommandAvailable() => CommandExists;

        public Task<DockerCommandResult> RunAsync(string arguments, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            lock (_calls)
                _calls.Add(arguments);
            return Task.FromResult(new DockerCommandResult(1, string.Empty));
        }
    }
}
