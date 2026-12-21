using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;

namespace ServicesChecker.UI.Tests.TestDoubles;

/// <summary>
/// Merged configuration for view model tests: the local lists come from the (mocked) repositories at call
/// time and all carry the origin <see cref="ItemOrigin.Local"/>; profile items and problems are set directly.
/// A throwing repository throws from <see cref="GetAsync"/>, like a broken file in a plain repository.
/// </summary>
internal sealed class FakeMergedConfiguration : IMergedConfigurationService
{
    private readonly IServiceRepository? _services;
    private readonly ILogFileRepository? _logFiles;

    public FakeMergedConfiguration(IServiceRepository? services = null, ILogFileRepository? logFiles = null)
    {
        _services = services;
        _logFiles = logFiles;
    }

    public List<ServiceInfo> ProfileServices { get; } = [];
    public List<LogFileInfo> ProfileLogFiles { get; } = [];
    public List<ConfigProblem> Problems { get; } = [];
    public ProfileLoadResult Profile { get; set; } = new();
    public List<bool> RefreshRequests { get; } = [];

    public async Task<MergedConfiguration> GetAsync(bool refreshProfile = false, CancellationToken cancellationToken = default)
    {
        RefreshRequests.Add(refreshProfile);

        var local = _services is null ? [] : (await _services.GetAllAsync(cancellationToken)) ?? [];
        var localLogs = _logFiles is null ? [] : (await _logFiles.GetAllAsync(cancellationToken)) ?? [];

        return new MergedConfiguration
        {
            Services = Merge(ProfileServices, local, s => s.Name),
            LogFiles = Merge(ProfileLogFiles, localLogs, l => l.FilePath),
            Problems = Problems.ToList(),
            Profile = Profile
        };
    }

    private static List<ConfigItem<T>> Merge<T>(List<T> profile, IReadOnlyList<T> local, Func<T, string> key)
    {
        var localKeys = local.Select(key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var profileKeys = profile.Select(key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = profile.Where(p => !localKeys.Contains(key(p))).Select(p => new ConfigItem<T>(p, ItemOrigin.Profile)).ToList();
        result.AddRange(local.Select(l => new ConfigItem<T>(l, profileKeys.Contains(key(l)) ? ItemOrigin.LocalOverride : ItemOrigin.Local)));
        return result;
    }
}
