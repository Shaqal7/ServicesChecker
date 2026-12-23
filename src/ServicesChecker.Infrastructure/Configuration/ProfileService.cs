using System.Text.Json;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Persistence;

namespace ServicesChecker.Infrastructure.Configuration;

/// <summary>
/// Loads the team profile and keeps the last good copy in <c>profile-cache.json</c>. The cache is only
/// written after a successful read and schema check, and only used for the same profile path.
/// </summary>
public sealed class ProfileService : IProfileService
{
    private static readonly JsonSerializerOptions CacheJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly ISettingsRepository _settings;
    private readonly IProfileReader _reader;
    private readonly IEnvironmentVariables _environment;
    private readonly IFileSystemService _fileSystem;
    private readonly ProfileLoadOptions _options;
    private readonly TimeProvider _timeProvider;

    public ProfileService(
        ISettingsRepository settings,
        IProfileReader reader,
        IEnvironmentVariables environment,
        IFileSystemService fileSystem,
        ProfileLoadOptions options,
        TimeProvider timeProvider)
    {
        _settings = settings;
        _reader = reader;
        _environment = environment;
        _fileSystem = fileSystem;
        _options = options;
        _timeProvider = timeProvider;
    }

    private string CachePath => Path.Combine(_fileSystem.GetAppDirectory(), ConfigurationFiles.ProfileCache);

    public async Task<ProfileLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        var problems = new List<ConfigProblem>();

        AppSettings settings;
        try
        {
            settings = await _settings.GetAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            settings = new AppSettings();
            problems.Add(new ConfigProblem(ConfigurationFiles.Settings, ConfigProblem.WholeFileEntry, $"cannot read settings: {ex.Message}"));
        }

        var variable = _environment.Get(ConfigurationFiles.ProfileEnvironmentVariable);
        var fromEnvironment = !string.IsNullOrWhiteSpace(variable);
        var path = (fromEnvironment ? variable : settings.ProfilePath)?.Trim();

        if (string.IsNullOrEmpty(path))
            return new ProfileLoadResult { State = ProfileState.None, Problems = problems };

        if (!Path.IsPathFullyQualified(path))
        {
            const string reason = "the profile path must be absolute (local or UNC); a relative path is ignored";
            problems.Add(new ConfigProblem(
                fromEnvironment ? ConfigurationFiles.ProfileEnvironmentVariable : ConfigurationFiles.Settings, "profilePath", reason));
            return new ProfileLoadResult { State = ProfileState.None, Reason = reason, Problems = problems };
        }

        string failure;
        try
        {
            var text = await ReadWithTimeoutAsync(path, cancellationToken);
            var parsed = ConfigurationParser.ParseProfile(text, path);
            if (parsed.Content is not null)
            {
                await TryWriteCacheAsync(path, text, problems, cancellationToken);
                problems.AddRange(parsed.Problems);
                return new ProfileLoadResult
                {
                    State = ProfileState.Loaded,
                    Content = parsed.Content,
                    Path = path,
                    PathFromEnvironment = fromEnvironment,
                    Problems = problems
                };
            }

            failure = parsed.FailureReason ?? "the profile is invalid";
        }
        catch (TimeoutException)
        {
            failure = $"timed out after {_options.LoadTimeout.TotalSeconds:0.#} s waiting for the profile file";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failure = ex.Message;
        }

        return await FallBackToCacheAsync(path, fromEnvironment, failure, problems, cancellationToken);
    }

    private async Task<string> ReadWithTimeoutAsync(string path, CancellationToken cancellationToken)
    {
        // Opening a file on a network share can block a thread for a long time and cannot be cancelled,
        // so the read runs on the thread pool and is abandoned when the time limit passes.
        var read = Task.Run(() => _reader.ReadAllTextAsync(path, cancellationToken), CancellationToken.None);
        _ = read.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        return await read.WaitAsync(_options.LoadTimeout, _timeProvider, cancellationToken);
    }

    private async Task TryWriteCacheAsync(string path, string profileText, List<ConfigProblem> problems, CancellationToken cancellationToken)
    {
        try
        {
            var cache = new ProfileCacheFile { SourcePath = path, CachedAtUtc = DateTime.UtcNow, Profile = profileText };
            await AtomicFileWriter.WriteAllTextAsync(CachePath, JsonSerializer.Serialize(cache, CacheJson), cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problems.Add(new ConfigProblem(ConfigurationFiles.ProfileCache, ConfigProblem.WholeFileEntry, $"cannot update the profile cache: {ex.Message}"));
        }
    }

    private async Task<ProfileLoadResult> FallBackToCacheAsync(
        string path, bool fromEnvironment, string failure, List<ConfigProblem> problems, CancellationToken cancellationToken)
    {
        var cache = await TryReadCacheAsync(path, cancellationToken);
        if (cache is null)
        {
            return new ProfileLoadResult
            {
                State = ProfileState.Unavailable,
                Path = path,
                PathFromEnvironment = fromEnvironment,
                Reason = failure,
                Problems = problems
            };
        }

        problems.AddRange(cache.Value.Parsed.Problems);
        return new ProfileLoadResult
        {
            State = ProfileState.Cached,
            Content = cache.Value.Parsed.Content,
            Path = path,
            PathFromEnvironment = fromEnvironment,
            CachedAtUtc = cache.Value.CachedAtUtc,
            Reason = failure,
            Problems = problems
        };
    }

    private async Task<(ConfigParseResult Parsed, DateTime CachedAtUtc)?> TryReadCacheAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            if (!_fileSystem.FileExists(CachePath))
                return null;

            var json = await _fileSystem.ReadAllTextAsync(CachePath, cancellationToken);
            var cache = JsonSerializer.Deserialize<ProfileCacheFile>(json, CacheJson);
            if (cache?.SourcePath is null || cache.Profile is null || !SamePath(cache.SourcePath, path))
                return null;

            var parsed = ConfigurationParser.ParseProfile(cache.Profile, $"{path} (cached copy)");
            return parsed.Content is null ? null : (parsed, cache.CachedAtUtc);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static bool SamePath(string a, string b)
    {
        static string Normalize(string p)
        {
            try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)); }
            catch (ArgumentException) { return p; }
        }

        return string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);
    }

    private sealed class ProfileCacheFile
    {
        public string? SourcePath { get; set; }
        public DateTime CachedAtUtc { get; set; }
        public string? Profile { get; set; }
    }
}
