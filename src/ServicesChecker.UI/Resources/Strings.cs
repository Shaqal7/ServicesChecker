using System.Globalization;
using System.Resources;

namespace ServicesChecker.UI.Resources;

/// <summary>
/// Typed access to the texts in <c>Strings.resx</c>, usable from code and from XAML
/// (<c>{x:Static res:Strings.Name}</c>). Add a property here for every new resource entry.
/// </summary>
public static class Strings
{
    private static readonly ResourceManager Manager = new("ServicesChecker.UI.Resources.Strings", typeof(Strings).Assembly);

    /// <summary>Format with one argument: the PID list of the blocking processes.</summary>
    public static string UpdateBlockedByProcesses => Get(nameof(UpdateBlockedByProcesses));

    public static string ConfigProfileHeader => Get(nameof(ConfigProfileHeader));

    public static string ConfigProfilePathLabel => Get(nameof(ConfigProfilePathLabel));

    /// <summary>Format with arguments: variable name.</summary>
    public static string ConfigProfilePathFromVariable => Get(nameof(ConfigProfilePathFromVariable));

    public static string ConfigPackagesRootLabel => Get(nameof(ConfigPackagesRootLabel));

    public static string ConfigDockerModeLabel => Get(nameof(ConfigDockerModeLabel));

    public static string ConfigSaveSettings => Get(nameof(ConfigSaveSettings));

    public static string ConfigRefreshProfile => Get(nameof(ConfigRefreshProfile));

    public static string DockerModeAuto => Get(nameof(DockerModeAuto));

    public static string DockerModeEnabled => Get(nameof(DockerModeEnabled));

    public static string DockerModeDisabled => Get(nameof(DockerModeDisabled));

    public static string ProfileStateNone => Get(nameof(ProfileStateNone));

    /// <summary>Format with arguments: path.</summary>
    public static string ProfileStateLoaded => Get(nameof(ProfileStateLoaded));

    /// <summary>Format with arguments: reason, copy time.</summary>
    public static string ProfileStateCached => Get(nameof(ProfileStateCached));

    /// <summary>Format with arguments: reason.</summary>
    public static string ProfileStateUnavailable => Get(nameof(ProfileStateUnavailable));

    public static string SettingsSaved => Get(nameof(SettingsSaved));

    /// <summary>Format with arguments: error.</summary>
    public static string SettingsSaveFailed => Get(nameof(SettingsSaveFailed));

    /// <summary>Format with arguments: error.</summary>
    public static string SettingsLoadFailed => Get(nameof(SettingsLoadFailed));

    public static string ProfilePathMustBeAbsolute => Get(nameof(ProfilePathMustBeAbsolute));

    public static string PackagesRootMustBeAbsolute => Get(nameof(PackagesRootMustBeAbsolute));

    public static string OriginColumnHeader => Get(nameof(OriginColumnHeader));

    public static string OriginProfile => Get(nameof(OriginProfile));

    public static string OriginLocalOverride => Get(nameof(OriginLocalOverride));

    public static string OriginLocal => Get(nameof(OriginLocal));

    /// <summary>Format with arguments: item name.</summary>
    public static string ProfileItemReadOnly => Get(nameof(ProfileItemReadOnly));

    public static string ConfigProblemsHeader => Get(nameof(ConfigProblemsHeader));

    /// <summary>Format with arguments: file, entry, reason.</summary>
    public static string ConfigProblemFormat => Get(nameof(ConfigProblemFormat));

    /// <summary>Format with arguments: reason.</summary>
    public static string ServicesFileUnreadable => Get(nameof(ServicesFileUnreadable));

    public static string DockerNotRunning => Get(nameof(DockerNotRunning));

    public static string DockerNotInstalled => Get(nameof(DockerNotInstalled));

    public static string DockerStatisticsHidden => Get(nameof(DockerStatisticsHidden));

    private static string Get(string name) =>
        Manager.GetString(name, CultureInfo.CurrentUICulture) ?? $"[{name}]";
}
