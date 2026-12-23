using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Domain.Entities;

/// <summary>
/// Content of <c>deploy-state.json</c>: what was fetched per source and what is installed per deployment.
/// Keys are configuration names and compare without case.
/// </summary>
public sealed class DeployState
{
    public Dictionary<string, SourceState> Sources { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, DeploymentState> Deployments { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Rebuilds both dictionaries with case-insensitive keys (a deserializer creates ordinal ones).
    /// For keys that differ only in case the last one wins.
    /// </summary>
    public DeployState WithCaseInsensitiveKeys()
    {
        Sources = Rebuild(Sources);
        Deployments = Rebuild(Deployments);
        return this;
    }

    private static Dictionary<string, T> Rebuild<T>(Dictionary<string, T>? source)
    {
        var result = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        if (source is null)
            return result;
        foreach (var (key, value) in source)
        {
            if (value is not null)
                result[key] = value;
        }
        return result;
    }
}

/// <summary>Last fetched package of a source.</summary>
public sealed class SourceState
{
    /// <summary>Package identity (spec 4.6); null when the source has none (<c>wholeFolder</c>).</summary>
    public string? Identity { get; set; }

    /// <summary>Displayed version: folder name or file name without extension.</summary>
    public string? Version { get; set; }

    public DateTimeOffset? FetchedAt { get; set; }

    /// <summary>
    /// New for every fetch that replaced the source folder, so it tells two fetches apart even when the package has
    /// no identity or kept it; a deploy confirmation is bound to it. Null while a fetch replaces the folder, and
    /// after a fetch that replaced it but could not save its state: what the folder holds is then unknown.
    /// </summary>
    public string? FetchId { get; set; }
}

/// <summary>What a deployment installed and the backups that can restore the previous installation.</summary>
public sealed class DeploymentState
{
    /// <summary>Identity of the last package whose deployment fully succeeded; null when none.</summary>
    public string? DeployedIdentity { get; set; }
    public string? DeployedVersion { get; set; }
    public DateTimeOffset? DeployedAt { get; set; }

    /// <summary>Identity of the package whose files are in the installation now (may differ after a failed run).</summary>
    public string? InstalledIdentity { get; set; }
    public string? InstalledVersion { get; set; }

    /// <summary>Whether the run that installed <see cref="InstalledIdentity"/> succeeded.</summary>
    public bool InstalledSucceeded { get; set; }

    /// <summary>Relative paths of the files written by the last copy (cleanup works only on these).</summary>
    public List<string> Manifest { get; set; } = [];

    /// <summary>Backups, oldest first.</summary>
    public List<BackupRecord> Backups { get; set; } = [];
}

/// <summary>A deployment backup in <c>packagesRoot\_backups\&lt;segment&gt;\&lt;directory&gt;</c>.</summary>
public sealed class BackupRecord
{
    /// <summary>Name of the time-stamped backup directory.</summary>
    public string Directory { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public BackupStatus Status { get; set; } = BackupStatus.Pending;

    /// <summary>Installation identity before the run that created this backup.</summary>
    public string? PreviousIdentity { get; set; }
    public string? PreviousVersion { get; set; }
    public bool PreviousSucceeded { get; set; }

    /// <summary>Manifest before the run that created this backup.</summary>
    public List<string> PreviousManifest { get; set; } = [];
}
