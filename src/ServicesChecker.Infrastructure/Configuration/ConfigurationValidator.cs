using System.Text.Json;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Services;

namespace ServicesChecker.Infrastructure.Configuration;

/// <summary>
/// Entry-level rules for package sources, deployments and keyed lists (spec 4.3 - 4.5).
/// Every method returns the reasons an entry is rejected; an empty result means the entry is valid.
/// </summary>
public static class ConfigurationValidator
{
    public static List<string> ValidatePackageSource(PackageSource source, JsonElement? raw = null)
    {
        var reasons = new List<string>();
        var rawPresent = raw is null ? _ => true : (Func<string, bool>)(name => ConfigurationParser.HasValue(raw.Value, name));

        RequireText(reasons, rawPresent, "name", source.Name);
        RequireText(reasons, rawPresent, "source", source.Source);
        if (!string.IsNullOrWhiteSpace(source.Source) && !Path.IsPathFullyQualified(source.Source))
            reasons.Add("source must be an absolute path (local or UNC)");

        var hasPick = rawPresent("pick");
        var hasAction = rawPresent("action");
        if (!hasPick) reasons.Add("required field 'pick' is missing");
        if (!hasAction) reasons.Add("required field 'action' is missing");

        if (!rawPresent("target"))
            reasons.Add("required field 'target' is missing");
        else
            reasons.AddRange(ValidateTarget(source.Target).Select(r => "target " + r));

        if (!string.IsNullOrWhiteSpace(source.Inner) && hasPick && source.Pick != PackagePick.NewestFolder)
            reasons.Add("inner can only be used with pick 'newestFolder'");

        if (hasPick && hasAction && source.Action == PackageAction.Extract && !ExtractsZip(source))
            reasons.Add("action 'extract' needs a zip file: use pick 'newestFile' with a *.zip pattern, or 'newestFolder' with a .zip inner pattern");

        return reasons;
    }

    public static List<string> ValidateDeployment(Deployment deployment, JsonElement? raw = null)
    {
        var reasons = new List<string>();
        var rawPresent = raw is null ? _ => true : (Func<string, bool>)(name => ConfigurationParser.HasValue(raw.Value, name));

        RequireText(reasons, rawPresent, "name", deployment.Name);
        RequireText(reasons, rawPresent, "from", deployment.From);

        if (!rawPresent("installDir"))
            reasons.Add("required field 'installDir' is missing");
        else if (!IsAbsolute(deployment.InstallDir))
            reasons.Add("installDir must be an absolute path");

        PositiveSeconds(reasons, "stopTimeoutSeconds", deployment.StopTimeoutSeconds);
        PositiveSeconds(reasons, "startTimeoutSeconds", deployment.StartTimeoutSeconds);
        PositiveSeconds(reasons, "verifyTimeoutSeconds", deployment.VerifyTimeoutSeconds);
        if (deployment.KeepBackups < 1)
            reasons.Add("keepBackups must be at least 1");

        // A name that can match no process would leave the program running without a word.
        if (deployment.CloseProcesses.Any(n => string.IsNullOrWhiteSpace(n) || InstalledProcess.ProcessNameOf(n).Length == 0))
            reasons.Add("closeProcesses must not contain empty process names");
        else if (deployment.CloseProcesses.Any(n => n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            reasons.Add("closeProcesses must contain file names, without a folder or wildcards");
        if (deployment.StopServices.Any(string.IsNullOrWhiteSpace))
            reasons.Add("stopServices must not contain empty service names");
        if (deployment.KillOnStopTimeout.Any(string.IsNullOrWhiteSpace))
            reasons.Add("killOnStopTimeout must not contain empty process names");

        if (deployment.PostDeploy is { } post)
        {
            if (!IsAbsolute(post.Command))
                reasons.Add("postDeploy.command must be an absolute path");
            PositiveSeconds(reasons, "postDeploy.timeoutSeconds", post.TimeoutSeconds);
        }

        return reasons;
    }

    /// <summary>
    /// Reasons a log file of the profile is rejected. The application may delete the file, so its path has to be
    /// shown as it is resolved: absolute, without "." or ".." segments and without control or formatting characters
    /// (bidirectional overrides can make a path read as another one). An empty path is left to the key check. The
    /// file name is the label of the entry and must not contain such characters either.
    /// </summary>
    public static List<string> ValidateLogFile(LogFileInfo logFile)
    {
        var reasons = new List<string>();
        if (DisplayText.HasHiddenCharacters(logFile.FileName ?? string.Empty))
            reasons.Add("fileName must not contain control or formatting characters");

        var path = logFile.FilePath;
        if (string.IsNullOrWhiteSpace(path))
            return reasons;

        if (!Path.IsPathFullyQualified(path))
            reasons.Add("filePath must be an absolute path (local or UNC)");
        if (path.Split('\\', '/').Any(s => s is "." or ".."))
            reasons.Add("filePath must not contain '.' or '..' segments");
        if (DisplayText.HasHiddenCharacters(path))
            reasons.Add("filePath must not contain control or formatting characters");
        return reasons;
    }

    /// <summary>Reasons a package target is invalid, phrased to follow the word "target".</summary>
    public static List<string> ValidateTarget(string? target)
    {
        var reasons = new List<string>();
        if (string.IsNullOrWhiteSpace(target))
        {
            reasons.Add("must not be empty");
            return reasons;
        }

        var rooted = target[0] is '\\' or '/' || (target.Length >= 2 && target[1] == ':') || Path.IsPathRooted(target);
        if (rooted)
            reasons.Add("must be a relative path under the working folder (no drive letter, no leading separator)");

        var segments = target.Split('\\', '/');
        if (segments.Any(s => s == ".."))
            reasons.Add("must not contain a '..' segment");
        if (target.StartsWith('_'))
            reasons.Add("must not start with '_' (reserved for _staging and _backups)");

        var invalid = Path.GetInvalidFileNameChars();
        if (!rooted && segments.Any(s => s.IndexOfAny(invalid) >= 0))
            reasons.Add("contains characters that are not allowed in a folder name");

        return reasons;
    }

    /// <summary>
    /// Drops entries with an empty key and later entries whose key repeats (ignoring case) within one file.
    /// </summary>
    public static (List<T> Kept, List<ConfigProblem> Problems) FilterKeyed<T>(
        IReadOnlyList<(T Item, string Entry)> entries, string file, string keyName, Func<T, string?> key)
    {
        var kept = new List<T>();
        var problems = new List<ConfigProblem>();
        var firstSeen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (item, entry) in entries)
        {
            var itemKey = key(item);
            if (string.IsNullOrWhiteSpace(itemKey))
            {
                problems.Add(new ConfigProblem(file, entry, $"'{keyName}' must not be empty"));
                continue;
            }

            if (firstSeen.TryGetValue(itemKey, out var first))
            {
                problems.Add(new ConfigProblem(file, entry, $"duplicate {keyName} '{itemKey}' (already defined by {first})"));
                continue;
            }

            firstSeen[itemKey] = entry;
            kept.Add(item);
        }

        return (kept, problems);
    }

    /// <summary>Applies <see cref="FilterKeyed{T}"/> to an already typed local list read as a whole.</summary>
    public static (List<T> Kept, List<ConfigProblem> Problems) FilterLocal<T>(
        IReadOnlyList<T> items, string section, string file, string keyName, Func<T, string?> key) =>
        FilterLocalEntries(items.Select((item, i) => (item, i)).ToList(), section, file, keyName, key);

    /// <summary>
    /// Applies <see cref="FilterKeyed{T}"/> to typed local entries labelled with their index in the file, which differs
    /// from the position in the list when the file had entries that could not be read.
    /// </summary>
    public static (List<T> Kept, List<ConfigProblem> Problems) FilterLocalEntries<T>(
        IReadOnlyList<(T Item, int Index)> items, string section, string file, string keyName, Func<T, string?> key)
    {
        var entries = items
            .Select(e => (e.Item, $"{section}[{e.Index}]" + (string.IsNullOrWhiteSpace(key(e.Item)) ? "" : $" \"{key(e.Item)}\"")))
            .ToList();
        return FilterKeyed(entries, file, keyName, key);
    }

    private static bool ExtractsZip(PackageSource source) => source.Pick switch
    {
        PackagePick.NewestFile => EndsWithZip(source.EffectivePattern),
        PackagePick.NewestFolder => EndsWithZip(source.Inner),
        _ => false
    };

    private static bool EndsWithZip(string? pattern) =>
        pattern is not null && pattern.Trim().EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    private static bool IsAbsolute(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path);

    private static void RequireText(List<string> reasons, Func<string, bool> present, string field, string? value)
    {
        if (!present(field))
            reasons.Add($"required field '{field}' is missing");
        else if (string.IsNullOrWhiteSpace(value))
            reasons.Add($"'{field}' must not be empty");
    }

    private static void PositiveSeconds(List<string> reasons, string field, int value)
    {
        if (value <= 0)
            reasons.Add($"{field} must be greater than 0");
    }
}
