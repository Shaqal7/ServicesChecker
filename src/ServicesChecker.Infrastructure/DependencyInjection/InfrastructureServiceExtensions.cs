using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Infrastructure.Configuration;
using ServicesChecker.Infrastructure.Operations;
using ServicesChecker.Infrastructure.Persistence;
using ServicesChecker.Infrastructure.Services;

namespace ServicesChecker.Infrastructure.DependencyInjection;

public static class InfrastructureServiceExtensions
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        // Services
        services.AddSingleton<IFileSystemService, FileSystemService>();
        services.AddSingleton<IWindowsServiceManager, WindowsServiceManager>();
        services.AddSingleton<IDockerStorageService, DockerStorageService>();
        services.AddSingleton<IDockerCommandRunner, DockerCommandRunner>();
        services.AddSingleton<IDockerContainerManager, DockerContainerManager>();
        services.AddSingleton<IDockerFeatureService, DockerFeatureService>();

        // HTTP client for REST endpoint checking
        services.AddHttpClient<IRestEndpointChecker, RestEndpointChecker>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, _, _, _) => true // Allow self-signed certs
        });

        // HTTP client for update checking
        services.AddHttpClient<IUpdateService, GitHubUpdateService>(client =>
        {
            client.DefaultRequestHeaders.Add("Accept", "application/vnd.github+json");
            client.DefaultRequestHeaders.Add("User-Agent", "ServicesChecker");
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        // Repositories
        services.AddSingleton<IServiceRepository, JsonServiceRepository>();
        services.AddSingleton<ILogFileRepository, JsonLogFileRepository>();
        services.AddSingleton<ISettingsRepository, JsonSettingsRepository>();
        services.AddSingleton<IPackagesConfigRepository, JsonPackagesConfigRepository>();

        // Profile and merged configuration
        services.AddSingleton(new ProfileLoadOptions());
        services.AddSingleton<IProfileReader, FileProfileReader>();
        services.AddSingleton<IEnvironmentVariables, SystemEnvironmentVariables>();
        services.AddSingleton<IProfileService, ProfileService>();
        services.AddSingleton<IMergedConfigurationService, MergedConfigurationService>();

        // Operations shared by the GUI and the --mcp process: locks, deploy state, operation log
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(new DeployStateStoreOptions());
        services.AddSingleton<IOperationLock, FileOperationLock>();
        services.AddSingleton<IDeployStateStore, JsonDeployStateStore>();
        services.AddSingleton<IOperationLog, FileOperationLog>();

        // Package fetch into the working folder
        services.AddSingleton<IPackageFetchService, PackageFetchService>();

        // Deployment, rollback and update: processes for kill and post-deploy commands
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton(new DeploymentOptions());
        services.AddSingleton<IDeploymentService, DeploymentService>();

        return services;
    }
}
