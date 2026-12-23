using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Infrastructure.Configuration;

/// <summary>
/// Merges the profile with local configuration (spec 4.5): a local item with the key of a profile item
/// replaces it whole, and cross-list rules (source of a deployment, unique and non-nested targets)
/// are checked on the merged result.
/// </summary>
public static class ConfigurationMerger
{
    public static MergedConfiguration Merge(
        ProfileLoadResult profile,
        IReadOnlyList<ServiceInfo> localServices,
        IReadOnlyList<LogFileInfo> localLogFiles,
        IReadOnlyList<PackageSource> localSources,
        IReadOnlyList<Deployment> localDeployments,
        string? packagesRoot,
        IReadOnlyList<ConfigProblem> inputProblems)
    {
        var problems = new List<ConfigProblem>(inputProblems);
        var content = profile.Content;
        var profileFile = profile.Path ?? "profile";

        var services = MergeList(content?.Services ?? [], localServices, s => s.Name);
        var logFiles = MergeList(content?.LogFiles ?? [], localLogFiles, l => l.FilePath);
        var sources = MergeList(content?.PackageSources ?? [], localSources, s => s.Name);
        var deployments = MergeList(content?.Deployments ?? [], localDeployments, d => d.Name);

        string FileOf(ItemOrigin origin) => origin == ItemOrigin.Profile ? profileFile : ConfigurationFiles.Packages;

        sources = CheckTargets(sources, packagesRoot, FileOf, problems);

        var knownSources = new HashSet<string>(sources.Select(s => s.Item.Name), StringComparer.OrdinalIgnoreCase);
        var validDeployments = new List<ConfigItem<Deployment>>();
        foreach (var deployment in deployments)
        {
            if (knownSources.Contains(deployment.Item.From))
            {
                validDeployments.Add(deployment);
                continue;
            }

            problems.Add(new ConfigProblem(FileOf(deployment.Origin), $"deployments \"{deployment.Item.Name}\"",
                $"source '{deployment.Item.From}' does not exist in the merged package sources"));
        }

        return new MergedConfiguration
        {
            Services = services,
            LogFiles = logFiles,
            PackageSources = sources,
            Deployments = validDeployments,
            Problems = problems,
            Profile = profile,
            PackagesRoot = packagesRoot
        };
    }

    private static List<ConfigItem<T>> MergeList<T>(IReadOnlyList<T> profileItems, IReadOnlyList<T> localItems, Func<T, string> key)
    {
        var localKeys = new HashSet<string>(localItems.Select(key), StringComparer.OrdinalIgnoreCase);
        var profileKeys = new HashSet<string>(profileItems.Select(key), StringComparer.OrdinalIgnoreCase);

        var result = profileItems
            .Where(p => !localKeys.Contains(key(p)))
            .Select(p => new ConfigItem<T>(p, ItemOrigin.Profile))
            .ToList();
        result.AddRange(localItems.Select(l =>
            new ConfigItem<T>(l, profileKeys.Contains(key(l)) ? ItemOrigin.LocalOverride : ItemOrigin.Local)));
        return result;
    }

    private static List<ConfigItem<PackageSource>> CheckTargets(
        List<ConfigItem<PackageSource>> sources, string? packagesRoot, Func<ItemOrigin, string> fileOf, List<ConfigProblem> problems)
    {
        var candidates = new List<ConfigItem<PackageSource>>();
        foreach (var source in sources)
        {
            if (packagesRoot is not null && !IsInsideRoot(packagesRoot, source.Item.Target))
            {
                problems.Add(new ConfigProblem(fileOf(source.Origin), Entry(source.Item),
                    $"target '{source.Item.Target}' resolves outside the working folder"));
                continue;
            }

            candidates.Add(source);
        }

        // Targets are compared as the folders they resolve to, so equivalent spellings (.\A, A., "A ") collide.
        var comparisonRoot = packagesRoot ?? FallbackRoot;
        var resolved = candidates.Select(c => ComparablePath(comparisonRoot, c.Item.Target)).ToList();
        var conflicting = new HashSet<int>();
        for (var i = 0; i < candidates.Count; i++)
        {
            for (var j = i + 1; j < candidates.Count; j++)
            {
                if (!TargetsConflict(resolved[i], resolved[j]))
                    continue;

                conflicting.Add(i);
                conflicting.Add(j);
                problems.Add(ConflictProblem(candidates[i], candidates[j], fileOf));
                problems.Add(ConflictProblem(candidates[j], candidates[i], fileOf));
            }
        }

        return candidates.Where((_, index) => !conflicting.Contains(index)).ToList();
    }

    private static ConfigProblem ConflictProblem(
        ConfigItem<PackageSource> subject, ConfigItem<PackageSource> other, Func<ItemOrigin, string> fileOf) =>
        new(fileOf(subject.Origin), Entry(subject.Item),
            $"target '{subject.Item.Target}' is not unique or is nested with target '{other.Item.Target}' of source '{other.Item.Name}'");

    private static string Entry(PackageSource source) => $"packageSources \"{source.Name}\"";

    private static bool IsInsideRoot(string root, string target)
    {
        try
        {
            var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(Path.Combine(rootFull, target));
            return full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) && full.Length > rootFull.Length;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Stand-in root for comparing targets when no working folder is configured.</summary>
    private static string FallbackRoot => Path.TrimEndingDirectorySeparator(Path.Combine(AppContext.BaseDirectory, "packages"));

    /// <summary>
    /// Lower-case full path the target resolves to under <paramref name="root"/>, as Windows resolves it
    /// ("." and ".." segments, trailing dots and spaces); the raw text when the path cannot be resolved.
    /// </summary>
    private static string ComparablePath(string root, string target)
    {
        try
        {
            var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(Path.Combine(rootFull, target));
            return Path.TrimEndingDirectorySeparator(full).Replace('/', '\\').ToLowerInvariant();
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return target.Replace('/', '\\').Trim('\\').ToLowerInvariant();
        }
    }

    private static bool TargetsConflict(string left, string right) =>
        left == right
        || left.StartsWith(right + "\\", StringComparison.Ordinal)
        || right.StartsWith(left + "\\", StringComparison.Ordinal);
}
