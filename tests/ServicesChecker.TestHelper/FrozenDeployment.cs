using System.Text.Json;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Operations;
using ServicesChecker.Infrastructure.Services;

namespace ServicesChecker.TestHelper;

/// <summary>Configuration written by a test for <c>deploy-freeze</c>.</summary>
public sealed class HelperDeployConfiguration
{
    public string? PackagesRoot { get; set; }
    public List<PackageSource> Sources { get; set; } = [];
    public List<Deployment> Deployments { get; set; } = [];
}

/// <summary>
/// A deployment that hangs in the middle of copying files, so a test can kill the process the way a crash
/// (or a closed MCP client) would: services through a fake that always succeeds, everything else real.
/// </summary>
internal static class FrozenDeployment
{
    public static async Task<int> RunAsync(IFileSystemService fileSystem, string configPath, string deployment, int files)
    {
        var configuration = JsonSerializer.Deserialize<HelperDeployConfiguration>(await File.ReadAllTextAsync(configPath))!;
        var merged = new StaticConfiguration(new MergedConfiguration
        {
            PackagesRoot = configuration.PackagesRoot,
            PackageSources = configuration.Sources.Select(s => new ConfigItem<PackageSource>(s, ItemOrigin.Local)).ToList(),
            Deployments = configuration.Deployments.Select(d => new ConfigItem<Deployment>(d, ItemOrigin.Local)).ToList()
        });

        var locks = new FileOperationLock(fileSystem);
        var state = new JsonDeployStateStore(fileSystem, new DeployStateStoreOptions { LockTimeout = TimeSpan.FromSeconds(30) });
        var log = new FileOperationLog(fileSystem, TimeProvider.System);
        var fetch = new PackageFetchService(merged, locks, state, log, fileSystem, TimeProvider.System);
        var service = new DeploymentService(
            merged, locks, state, log, fetch, new AlwaysSucceedingServices(), new ProcessRunner(), new AlwaysAvailableEndpoints(),
            TimeProvider.System, new DeploymentOptions());

        var report = await service.DeployAsync(deployment, force: true, progress: new FreezeAfterFiles(files));
        Console.WriteLine($"FINISHED {report.Status}");
        return 0;
    }

    private sealed class FreezeAfterFiles(int files) : IProgress<OperationProgress>
    {
        private int _copied;

        public void Report(OperationProgress value)
        {
            if (value.Code != DeploymentCodes.ProgressFile || ++_copied < files)
                return;
            Console.WriteLine("FROZEN");
            Console.Out.Flush();
            Thread.Sleep(Timeout.Infinite);
        }
    }

    private sealed class StaticConfiguration(MergedConfiguration configuration) : IMergedConfigurationService
    {
        public Task<MergedConfiguration> GetAsync(bool refreshProfile = false, CancellationToken cancellationToken = default) =>
            Task.FromResult(configuration);
    }

    private sealed class AlwaysAvailableEndpoints : IRestEndpointChecker
    {
        public Task<ServiceStatus> CheckHealthAsync(string url, CancellationToken cancellationToken = default) =>
            Task.FromResult(ServiceStatus.Available);

        public Task<(ServiceStatus Status, string? ResponseBody)> CheckHealthWithResponseAsync(string url, CancellationToken cancellationToken = default) =>
            Task.FromResult<(ServiceStatus, string?)>((ServiceStatus.Available, null));
    }

    private sealed class AlwaysSucceedingServices : IWindowsServiceManager
    {
        public Task<ServiceStatus> GetStatusAsync(string serviceName, CancellationToken cancellationToken = default) => Task.FromResult(ServiceStatus.Running);
        public Task StartAsync(string serviceName, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(string serviceName, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RestartAsync(string serviceName, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<string?> GetVersionAsync(string serviceName, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> GetExecutablePathAsync(string serviceName, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<bool> ServiceExistsAsync(string serviceName, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<ServiceControlResult> CheckControlAsync(string serviceName, CancellationToken cancellationToken = default) => Task.FromResult(ServiceControlResult.Success);
        public Task<ServiceControlResult> TryStopAsync(string serviceName, TimeSpan timeout, CancellationToken cancellationToken = default) => Task.FromResult(ServiceControlResult.Success);
        public Task<ServiceControlResult> TryStartAsync(string serviceName, TimeSpan timeout, CancellationToken cancellationToken = default) => Task.FromResult(ServiceControlResult.Success);
    }
}
