using FluentAssertions;
using Moq;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Operations;
using ServicesChecker.Infrastructure.Services;
using ServicesChecker.UI.Resources;
using ServicesChecker.UI.Tests.TestDoubles;
using ServicesChecker.UI.ViewModels;

namespace ServicesChecker.UI.Tests.ViewModels;

/// <summary>
/// The "Deploy" confirmation of the Packages tab over the real fetch and deployment services on a temporary
/// directory: what the user confirmed is what gets deployed, also when another process (the MCP server) fetches the
/// source between showing the confirmation and running the deployment. The deployment stops no services, so no
/// Windows service is needed.
/// </summary>
public sealed class PackagesTabDeployConfirmationTests : IDisposable
{
    private readonly string _app = Path.Combine(Path.GetTempPath(), $"sc_ui_{Guid.NewGuid():N}");
    private readonly string _share;
    private readonly string _install;
    private readonly PackageSource _source;
    private readonly Mock<IMergedConfigurationService> _configuration = new();
    private readonly IFileSystemService _fileSystem;
    private readonly FileOperationLock _lock;
    private readonly JsonDeployStateStore _state;

    public PackagesTabDeployConfirmationTests()
    {
        _share = Path.Combine(_app, "share");
        _install = Path.Combine(_app, "install");
        Directory.CreateDirectory(_share);
        Directory.CreateDirectory(_install);
        _fileSystem = new AppDirectoryFileSystem(_app);
        _lock = new FileOperationLock(_fileSystem);
        _state = new JsonDeployStateStore(_fileSystem, new DeployStateStoreOptions { LockTimeout = TimeSpan.FromSeconds(30) });
        _source = new PackageSource
        {
            Name = "App B config", Source = _share, Pick = PackagePick.WholeFolder, Action = PackageAction.Copy, Target = "AppB-config"
        };
        var deployment = new Deployment { Name = "App B config", From = "App B config", InstallDir = _install, StopServices = [] };
        _configuration.Setup(c => c.GetAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MergedConfiguration
            {
                PackageSources = [new ConfigItem<PackageSource>(_source, ItemOrigin.Local)],
                Deployments = [new ConfigItem<Deployment>(deployment, ItemOrigin.Local)],
                PackagesRoot = Path.Combine(_app, "work")
            });
    }

    public void Dispose()
    {
        if (Directory.Exists(_app))
            Directory.Delete(_app, recursive: true);
    }

    [Fact]
    public async Task Deploy_WholeFolderConfirmedThenFetchedAgainByAnotherProcess_IsRefusedWithPackageChanged()
    {
        File.WriteAllText(Path.Combine(_install, "app.json"), "v0");
        File.WriteAllText(Path.Combine(_share, "app.json"), "v1");
        var tab = await ConfirmedDeployAsync();

        File.WriteAllText(Path.Combine(_share, "app.json"), "v2 never confirmed");
        (await FetchService().FetchAsync("App B config")).Report.Status.Should().Be(OperationStatus.Success);
        await tab.ConfirmCommand.ExecuteAsync(null);

        var report = tab.Reports.Should().ContainSingle().Which;
        report.IsFailed.Should().BeTrue();
        report.Errors.Should().Contain(ReportTexts.Message(new OperationMessage(DeploymentCodes.PackageChanged, "App B config")));
        File.ReadAllText(Path.Combine(_install, "app.json")).Should().Be("v0");
    }

    [Fact]
    public async Task Reload_WholeFolderFetchedAgainByAnotherProcess_DismissesTheDeployConfirmation()
    {
        File.WriteAllText(Path.Combine(_share, "app.json"), "v1");
        var tab = await ConfirmedDeployAsync();

        File.WriteAllText(Path.Combine(_share, "app.json"), "v2 never confirmed");
        (await FetchService().FetchAsync("App B config")).Report.Status.Should().Be(OperationStatus.Success);
        await tab.RefreshCommand.ExecuteAsync(null);

        tab.Confirmation.Should().BeNull();
    }

    [Fact]
    public async Task Deploy_WholeFolderConfirmedAndNotFetchedAgain_DeploysTheConfirmedPackage()
    {
        File.WriteAllText(Path.Combine(_install, "app.json"), "v0");
        File.WriteAllText(Path.Combine(_share, "app.json"), "v1");
        var tab = await ConfirmedDeployAsync();

        await tab.RefreshCommand.ExecuteAsync(null);
        tab.Confirmation.Should().NotBeNull("nothing was fetched since the confirmation");
        await tab.ConfirmCommand.ExecuteAsync(null);

        var report = tab.Reports.Should().ContainSingle().Which;
        report.IsSuccess.Should().BeTrue(string.Join("; ", report.Errors));
        File.ReadAllText(Path.Combine(_install, "app.json")).Should().Be("v1");
    }

    /// <summary>Fetches the source from the tab, as the user does, and opens the "Deploy" confirmation.</summary>
    private async Task<PackagesTabViewModel> ConfirmedDeployAsync()
    {
        var tab = new PackagesTabViewModel(_configuration.Object, FetchService(), DeploymentService());
        await Wait.UntilAsync(() => tab.HasLoaded);
        await tab.Sources.Single().FetchCommand.ExecuteAsync(null);
        tab.Reports.Should().ContainSingle().Which.IsSuccess.Should().BeTrue();

        await tab.Deployments.Single().DeployCommand.ExecuteAsync(null);
        tab.Confirmation.Should().NotBeNull();
        return tab;
    }

    private PackageFetchService FetchService() =>
        new(_configuration.Object, _lock, _state, new FileOperationLog(_fileSystem, TimeProvider.System), _fileSystem, TimeProvider.System);

    private DeploymentService DeploymentService() =>
        new(_configuration.Object, _lock, _state, new FileOperationLog(_fileSystem, TimeProvider.System), FetchService(),
            Mock.Of<IWindowsServiceManager>(), new ProcessRunner(), Mock.Of<IRestEndpointChecker>(), TimeProvider.System,
            new DeploymentOptions());

    /// <summary>The real file system with the application directory (state, locks, log) in the temporary directory.</summary>
    private sealed class AppDirectoryFileSystem(string appDirectory) : IFileSystemService
    {
        private readonly FileSystemService _inner = new();

        public bool FileExists(string path) => _inner.FileExists(path);
        public long GetFileSize(string path) => _inner.GetFileSize(path);
        public DateTime? GetLastModified(string path) => _inner.GetLastModified(path);
        public Task DeleteFileAsync(string path, CancellationToken cancellationToken = default) => _inner.DeleteFileAsync(path, cancellationToken);
        public Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default) => _inner.ReadAllTextAsync(path, cancellationToken);
        public Task WriteAllTextAsync(string path, string content, CancellationToken cancellationToken = default) => _inner.WriteAllTextAsync(path, content, cancellationToken);
        public DiskSpaceInfo? GetDiskSpaceInfo(string path) => _inner.GetDiskSpaceInfo(path);
        public string GetAppDirectory() => appDirectory;
    }
}
