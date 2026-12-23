using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Domain.Entities;

/// <summary>A configuration item together with the place it comes from.</summary>
public sealed record ConfigItem<T>(T Item, ItemOrigin Origin);

/// <summary>A rejected configuration entry (or unreadable file) with the reason.</summary>
public sealed record ConfigProblem(string File, string Entry, string Reason)
{
    /// <summary><see cref="Entry"/> of a problem that concerns a whole file (unreadable or corrupt), not one entry in it.</summary>
    public const string WholeFileEntry = "(file)";
}

/// <summary>The four configuration lists read from one place (profile, cache or local files).</summary>
public class ProfileContent
{
    public List<ServiceInfo> Services { get; set; } = [];
    public List<LogFileInfo> LogFiles { get; set; } = [];
    public List<PackageSource> PackageSources { get; set; } = [];
    public List<Deployment> Deployments { get; set; } = [];
}

/// <summary>A service read from <c>services.json</c> with its index in the list of the file.</summary>
public sealed record ServicesFileEntry(ServiceInfo Service, int Index);

/// <summary>Content of <c>services.json</c> from one read: the readable services and the rejected entries.</summary>
public sealed record ServicesFileContent(IReadOnlyList<ServicesFileEntry> Services, IReadOnlyList<ConfigProblem> Rejected);

/// <summary>Content of <c>packages.json</c>: valid entries and the rejected ones.</summary>
public sealed record PackagesFileContent(
    IReadOnlyList<PackageSource> PackageSources,
    IReadOnlyList<Deployment> Deployments,
    IReadOnlyList<ConfigProblem> Problems);

/// <summary>Outcome of loading the team profile.</summary>
public sealed class ProfileLoadResult
{
    public ProfileState State { get; init; } = ProfileState.None;

    /// <summary>Profile content; null when <see cref="State"/> is None or Unavailable.</summary>
    public ProfileContent? Content { get; init; }

    public string? Path { get; init; }
    public bool PathFromEnvironment { get; init; }

    /// <summary>Time of the cached copy (UTC); set when <see cref="State"/> is Cached.</summary>
    public DateTime? CachedAtUtc { get; init; }

    /// <summary>Why the profile is not loaded from its path (Cached, Unavailable) or why it is not set (None).</summary>
    public string? Reason { get; init; }

    public IReadOnlyList<ConfigProblem> Problems { get; init; } = [];
}

/// <summary>The four lists after merging the profile with local configuration.</summary>
public sealed class MergedConfiguration
{
    public IReadOnlyList<ConfigItem<ServiceInfo>> Services { get; init; } = [];
    public IReadOnlyList<ConfigItem<LogFileInfo>> LogFiles { get; init; } = [];
    public IReadOnlyList<ConfigItem<PackageSource>> PackageSources { get; init; } = [];
    public IReadOnlyList<ConfigItem<Deployment>> Deployments { get; init; } = [];
    public IReadOnlyList<ConfigProblem> Problems { get; init; } = [];
    public ProfileLoadResult Profile { get; init; } = new();

    /// <summary>Absolute working folder for downloads; null when not set or invalid.</summary>
    public string? PackagesRoot { get; init; }
}
