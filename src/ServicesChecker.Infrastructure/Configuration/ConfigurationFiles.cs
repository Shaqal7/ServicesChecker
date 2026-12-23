namespace ServicesChecker.Infrastructure.Configuration;

/// <summary>
/// Single source of truth for the names of the files the application keeps next to its executable.
/// Repositories use these names and the self-update script excludes every protected file by name.
/// </summary>
public static class ConfigurationFiles
{
    public const string Settings = "settings.json";
    public const string Services = "services.json";
    public const string LogFiles = "logfiles.json";
    public const string Packages = "packages.json";
    public const string ProfileCache = "profile-cache.json";
    public const string DeployState = "deploy-state.json";
    public const string UpdateLog = "_update.log";

    /// <summary>Directory (next to the executable) with operation logs; it is not part of the release package.</summary>
    public const string LogsDirectoryName = "logs";

    /// <summary>
    /// File name prefix of the daily operation log in <see cref="LogsDirectoryName"/>: <c>operations-&lt;yyyyMMdd&gt;.log</c>,
    /// plus overflow files <c>operations-&lt;yyyyMMdd&gt;-&lt;suffix&gt;.log</c> of the same day.
    /// </summary>
    public const string OperationLogFilePrefix = "operations-";

    /// <summary>File name extension of the daily operation log.</summary>
    public const string OperationLogFileExtension = ".log";

    /// <summary>Directory (next to the executable) with lock files of running operations; it is not part of the release package.</summary>
    public const string LocksDirectoryName = "locks";

    /// <summary>Lock file in <see cref="LocksDirectoryName"/> that guards every read and write of <c>deploy-state.json</c>.</summary>
    public const string DeployStateLockFileName = "deploy-state.lock";

    /// <summary>Environment variable that overrides <c>settings.json</c> <c>profilePath</c>.</summary>
    public const string ProfileEnvironmentVariable = "SERVICESCHECKER_PROFILE";

    /// <summary>Files that a self-update must never overwrite or remove.</summary>
    public static IReadOnlyList<string> ProtectedFileNames { get; } =
    [
        Settings, Services, LogFiles, Packages, ProfileCache, DeployState, UpdateLog
    ];
}
