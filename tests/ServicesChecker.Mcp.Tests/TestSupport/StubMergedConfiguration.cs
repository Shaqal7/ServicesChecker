using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Mcp.Tests.TestSupport;

/// <summary>A merged configuration set up by the test; records whether each read asked for a fresh profile.</summary>
internal sealed class StubMergedConfiguration : IMergedConfigurationService
{
    public List<ConfigItem<ServiceInfo>> Services { get; } = [];
    public List<ConfigItem<LogFileInfo>> LogFiles { get; } = [];
    public List<ConfigItem<PackageSource>> PackageSources { get; } = [];
    public List<ConfigItem<Deployment>> Deployments { get; } = [];
    public List<ConfigProblem> Problems { get; } = [];
    public ProfileLoadResult Profile { get; set; } = new();
    public string? PackagesRoot { get; set; }
    public List<bool> RefreshRequests { get; } = [];

    public StubMergedConfiguration WithService(string name, ServiceType type = ServiceType.WindowsService, ItemOrigin origin = ItemOrigin.Local)
    {
        Services.Add(new ConfigItem<ServiceInfo>(new ServiceInfo { Name = name, Type = type }, origin));
        return this;
    }

    public StubMergedConfiguration WithLogFile(string name, string path, ItemOrigin origin = ItemOrigin.Local)
    {
        LogFiles.Add(new ConfigItem<LogFileInfo>(new LogFileInfo { FileName = name, FilePath = path }, origin));
        return this;
    }

    public StubMergedConfiguration WithSource(string name, ItemOrigin origin = ItemOrigin.Local)
    {
        PackageSources.Add(new ConfigItem<PackageSource>(
            new PackageSource { Name = name, Source = @"D:\Builds\" + name, Target = name }, origin));
        return this;
    }

    public StubMergedConfiguration WithDeployment(string name, string from, ItemOrigin origin = ItemOrigin.Local, params string[] stopServices)
    {
        Deployments.Add(new ConfigItem<Deployment>(
            new Deployment { Name = name, From = from, InstallDir = @"D:\Apps\" + name, StopServices = [.. stopServices] }, origin));
        return this;
    }

    public Task<MergedConfiguration> GetAsync(bool refreshProfile = false, CancellationToken cancellationToken = default)
    {
        RefreshRequests.Add(refreshProfile);
        return Task.FromResult(new MergedConfiguration
        {
            Services = [.. Services],
            LogFiles = [.. LogFiles],
            PackageSources = [.. PackageSources],
            Deployments = [.. Deployments],
            Problems = [.. Problems],
            Profile = Profile,
            PackagesRoot = PackagesRoot
        });
    }
}
