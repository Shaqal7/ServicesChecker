using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;

namespace ServicesChecker.Infrastructure.Configuration;

/// <summary>
/// Merges the team profile with the local files. Unreadable local files become problems instead of
/// exceptions, so one broken file never hides the rest of the configuration.
/// </summary>
public sealed class MergedConfigurationService : IMergedConfigurationService
{
    private readonly ISettingsRepository _settings;
    private readonly IProfileService _profile;
    private readonly IServiceRepository _services;
    private readonly ILogFileRepository _logFiles;
    private readonly IPackagesConfigRepository _packages;
    private readonly SemaphoreSlim _profileLock = new(1, 1);
    private ProfileLoadResult? _lastProfile;

    public MergedConfigurationService(
        ISettingsRepository settings,
        IProfileService profile,
        IServiceRepository services,
        ILogFileRepository logFiles,
        IPackagesConfigRepository packages)
    {
        _settings = settings;
        _profile = profile;
        _services = services;
        _logFiles = logFiles;
        _packages = packages;
    }

    public async Task<MergedConfiguration> GetAsync(bool refreshProfile = false, CancellationToken cancellationToken = default)
    {
        var problems = new List<ConfigProblem>();

        var packagesRoot = await ReadPackagesRootAsync(problems, cancellationToken);
        var profile = await GetProfileAsync(refreshProfile, cancellationToken);
        problems.AddRange(profile.Problems);

        var services = await ReadLocalAsync(ConfigurationFiles.Services,
            token => ReadLocalServicesAsync(problems, token), problems, cancellationToken);
        var (keptServices, serviceProblems) = ConfigurationValidator.FilterLocalEntries(
            services, "services", ConfigurationFiles.Services, "name", s => s.Name);
        problems.AddRange(serviceProblems);

        var logFiles = await ReadLocalAsync(ConfigurationFiles.LogFiles, _logFiles.GetAllAsync, problems, cancellationToken);
        var (keptLogFiles, logProblems) = ConfigurationValidator.FilterLocal(
            logFiles, "logFiles", ConfigurationFiles.LogFiles, "filePath", l => l.FilePath);
        problems.AddRange(logProblems);

        PackagesFileContent packages;
        try
        {
            packages = await _packages.GetAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            packages = new PackagesFileContent([], [], [new ConfigProblem(ConfigurationFiles.Packages, ConfigProblem.WholeFileEntry, ex.Message)]);
        }

        problems.AddRange(packages.Problems);

        return ConfigurationMerger.Merge(
            profile, keptServices, keptLogFiles, packages.PackageSources, packages.Deployments, packagesRoot, problems);
    }

    /// <summary>Reads the local services with their index in the file and reports the entries the repository had to leave out.</summary>
    private async Task<IReadOnlyList<(ServiceInfo Item, int Index)>> ReadLocalServicesAsync(List<ConfigProblem> problems, CancellationToken cancellationToken)
    {
        var content = await _services.GetEntriesAsync(cancellationToken);
        problems.AddRange(content.Rejected);
        return content.Services.Select(e => (e.Service, e.Index)).ToList();
    }

    private async Task<ProfileLoadResult> GetProfileAsync(bool refresh, CancellationToken cancellationToken)
    {
        await _profileLock.WaitAsync(cancellationToken);
        try
        {
            if (refresh || _lastProfile is null)
                _lastProfile = await _profile.LoadAsync(cancellationToken);
            return _lastProfile;
        }
        finally
        {
            _profileLock.Release();
        }
    }

    private async Task<string?> ReadPackagesRootAsync(List<ConfigProblem> problems, CancellationToken cancellationToken)
    {
        AppSettings settings;
        try
        {
            settings = await _settings.GetAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            problems.Add(new ConfigProblem(ConfigurationFiles.Settings, ConfigProblem.WholeFileEntry, $"cannot read settings: {ex.Message}"));
            return null;
        }

        var root = settings.PackagesRoot?.Trim();
        if (string.IsNullOrEmpty(root))
            return null;

        if (!Path.IsPathFullyQualified(root))
        {
            problems.Add(new ConfigProblem(ConfigurationFiles.Settings, "packagesRoot",
                "the working folder must be an absolute path; downloads and deployments are blocked until it is fixed"));
            return null;
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    }

    private static async Task<IReadOnlyList<T>> ReadLocalAsync<T>(
        string file, Func<CancellationToken, Task<IReadOnlyList<T>>> read, List<ConfigProblem> problems, CancellationToken cancellationToken)
    {
        try
        {
            return await read(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            problems.Add(new ConfigProblem(file, ConfigProblem.WholeFileEntry, $"cannot read the file: {ex.Message}"));
            return [];
        }
    }
}
