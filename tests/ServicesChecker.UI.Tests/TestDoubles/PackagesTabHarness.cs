using Moq;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.UI.ViewModels;

namespace ServicesChecker.UI.Tests.TestDoubles;

/// <summary>A Packages tab over mocked configuration, fetch and deployment services.</summary>
internal sealed class PackagesTabHarness
{
    public Mock<IMergedConfigurationService> Configuration { get; } = new();
    public Mock<IPackageFetchService> Fetch { get; } = new();
    public Mock<IDeploymentService> Deployments { get; } = new();

    public List<ConfigItem<PackageSource>> Sources { get; } = [];
    public List<ConfigItem<Deployment>> DeploymentItems { get; } = [];
    public List<ConfigProblem> Problems { get; } = [];
    public Dictionary<string, DeploymentInfo> Infos { get; } = [];
    public string? PackagesRoot { get; set; } = @"D:\Packages";

    public PackagesTabHarness()
    {
        Configuration.Setup(x => x.GetAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MergedConfiguration
            {
                PackageSources = Sources.ToList(),
                Deployments = DeploymentItems.ToList(),
                Problems = Problems.ToList(),
                PackagesRoot = PackagesRoot
            });
        Deployments.Setup(x => x.GetInfoAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string name, CancellationToken _) => Infos.GetValueOrDefault(name));
    }

    public PackagesTabHarness WithSource(string name, ItemOrigin origin = ItemOrigin.Local)
    {
        Sources.Add(new ConfigItem<PackageSource>(
            new PackageSource { Name = name, Source = @"\\server\builds\" + name, Target = name }, origin));
        return this;
    }

    public PackagesTabHarness WithDeployment(
        string name, ItemOrigin origin = ItemOrigin.Local, List<string>? stopServices = null, PostDeployCommand? postDeploy = null)
    {
        DeploymentItems.Add(new ConfigItem<Deployment>(
            new Deployment
            {
                Name = name,
                From = name,
                InstallDir = @"D:\Apps\" + name,
                StopServices = stopServices ?? ["Svc A", "Svc B"],
                PostDeploy = postDeploy
            },
            origin));
        return this;
    }

    /// <summary>A deployment info; the fetch id is <paramref name="fetchId"/>, by default the fetched version.</summary>
    public static DeploymentInfo Info(
        string name, string? deployed = "1.0", string? fetched = "1.1", bool newer = true, bool pending = false, int backups = 1,
        string? fetchId = null) =>
        new(name, name, deployed, deployed, null, deployed, true, fetched, fetched, null, newer, pending, backups, fetchId ?? fetched);

    public static OperationReport Report(string operation, string target, OperationStatus status = OperationStatus.Success) =>
        new() { Operation = operation, Target = target, Status = status };

    public async Task<PackagesTabViewModel> CreateAsync()
    {
        var viewModel = new PackagesTabViewModel(Configuration.Object, Fetch.Object, Deployments.Object);
        await Wait.UntilAsync(() => viewModel.HasLoaded);
        return viewModel;
    }
}
