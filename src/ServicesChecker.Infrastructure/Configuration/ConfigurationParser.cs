using System.Text.Json;
using System.Text.Json.Serialization;
using ServicesChecker.Domain.Entities;

namespace ServicesChecker.Infrastructure.Configuration;

/// <summary>Result of parsing a profile or <c>packages.json</c>.</summary>
public sealed class ConfigParseResult
{
    /// <summary>Valid entries; null when the document as a whole cannot be used (see <see cref="FailureReason"/>).</summary>
    public ProfileContent? Content { get; init; }

    public string? FailureReason { get; init; }
    public IReadOnlyList<ConfigProblem> Problems { get; init; } = [];
}

/// <summary>
/// Reads the profile and <c>packages.json</c>. Each entry is parsed and checked on its own, so one bad
/// entry is reported and skipped while the rest keeps working.
/// </summary>
public static class ConfigurationParser
{
    public const int SupportedSchemaVersion = 1;

    private static readonly JsonSerializerOptions EntryOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    public static ConfigParseResult ParseProfile(string json, string file) => Parse(json, file, checkSchema: true);

    public static ConfigParseResult ParsePackagesFile(string json, string file) => Parse(json, file, checkSchema: false);

    /// <summary>True when the object has the property (any letter case) with a value other than null.</summary>
    public static bool HasValue(JsonElement element, string name) =>
        TryGetProperty(element, name, out var value) && value.ValueKind != JsonValueKind.Null;

    private static ConfigParseResult Parse(string json, string file, bool checkSchema)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, DocumentOptions);
        }
        catch (JsonException ex)
        {
            return new ConfigParseResult { FailureReason = $"invalid JSON: {ex.Message}" };
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new ConfigParseResult { FailureReason = "invalid JSON: the document must be an object" };

            if (checkSchema)
            {
                var schemaFailure = CheckSchemaVersion(root);
                if (schemaFailure is not null)
                    return new ConfigParseResult { FailureReason = schemaFailure };
            }

            var problems = new List<ConfigProblem>();
            var content = new ProfileContent
            {
                Services = ParseSection<ServiceInfo>(root, "services", file, "name", s => s.Name, (_, _) => [], problems),
                LogFiles = ParseSection<LogFileInfo>(root, "logFiles", file, "filePath", l => l.FilePath,
                    (l, _) => ConfigurationValidator.ValidateLogFile(l), problems),
                PackageSources = ParseSection<PackageSource>(root, "packageSources", file, "name", s => s.Name,
                    (s, raw) => ConfigurationValidator.ValidatePackageSource(s, raw), problems),
                Deployments = ParseSection<Deployment>(root, "deployments", file, "name", d => d.Name, NormalizeAndValidateDeployment, problems)
            };

            return new ConfigParseResult { Content = content, Problems = problems };
        }
    }

    private static List<string> NormalizeAndValidateDeployment(Deployment deployment, JsonElement raw)
    {
        // JSON null for a list is read as null although the property is declared non-nullable.
        deployment.CloseProcesses ??= [];
        deployment.StopServices ??= [];
        deployment.KillOnStopTimeout ??= [];
        deployment.ExcludeDirs ??= [];
        deployment.ExcludeFiles ??= [];
        deployment.CompareFiles ??= [];
        deployment.VerifyEndpoints ??= [];
        return ConfigurationValidator.ValidateDeployment(deployment, raw);
    }

    private static string? CheckSchemaVersion(JsonElement root)
    {
        if (!HasValue(root, "schemaVersion"))
            return null;

        TryGetProperty(root, "schemaVersion", out var value);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var version) || version < 1)
            return "schemaVersion must be a positive integer";

        return version > SupportedSchemaVersion
            ? $"the profile uses schemaVersion {version}, newer than the supported {SupportedSchemaVersion}; update the application"
            : null;
    }

    private static List<T> ParseSection<T>(
        JsonElement root, string section, string file, string keyProperty, Func<T, string?> key,
        Func<T, JsonElement, IEnumerable<string>> validate, List<ConfigProblem> problems)
        where T : class
    {
        if (!HasValue(root, section))
            return [];

        TryGetProperty(root, section, out var array);
        if (array.ValueKind != JsonValueKind.Array)
        {
            problems.Add(new ConfigProblem(file, section, "the section must be an array"));
            return [];
        }

        var parsed = new List<(T Item, string Entry)>();
        var index = 0;
        foreach (var element in array.EnumerateArray())
        {
            var entry = Label(section, index++, element, keyProperty);
            if (element.ValueKind != JsonValueKind.Object)
            {
                problems.Add(new ConfigProblem(file, entry, "the entry must be an object"));
                continue;
            }

            T? item;
            try
            {
                item = element.Deserialize<T>(EntryOptions);
            }
            catch (JsonException ex)
            {
                problems.Add(new ConfigProblem(file, entry, $"invalid value: {ex.Message}"));
                continue;
            }

            if (item is null)
            {
                problems.Add(new ConfigProblem(file, entry, "the entry is empty"));
                continue;
            }

            var reasons = validate(item, element).ToList();
            if (reasons.Count > 0)
            {
                problems.Add(new ConfigProblem(file, entry, string.Join("; ", reasons)));
                continue;
            }

            parsed.Add((item, entry));
        }

        var (kept, keyProblems) = ConfigurationValidator.FilterKeyed(parsed, file, keyProperty, key);
        problems.AddRange(keyProblems);
        return kept;
    }

    private static string Label(string section, int index, JsonElement element, string keyProperty)
    {
        if (element.ValueKind == JsonValueKind.Object
            && TryGetProperty(element, keyProperty, out var key)
            && key.ValueKind == JsonValueKind.String
            && ReadString(key) is { } name
            && !string.IsNullOrWhiteSpace(name))
        {
            return $"{section}[{index}] \"{name}\"";
        }

        return $"{section}[{index}]";
    }

    /// <summary>The string value; null when it cannot be read as text (an escaped unpaired surrogate).</summary>
    private static string? ReadString(JsonElement value)
    {
        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }
}
