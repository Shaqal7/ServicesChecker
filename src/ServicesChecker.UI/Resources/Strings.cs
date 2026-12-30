using System.Globalization;
using System.Resources;

namespace ServicesChecker.UI.Resources;

/// <summary>
/// Typed access to the texts in <c>Strings.resx</c>, usable from code and from XAML
/// (<c>{x:Static res:Strings.Name}</c>). Add a property here for every new resource entry, except the
/// <c>Operation_</c>, <c>Step_</c> and <c>Message_</c> texts that <see cref="ReportTexts"/> looks up by code.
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

    /// <summary>Format with arguments: reason.</summary>
    public static string ServicesAutoRefreshFailed => Get(nameof(ServicesAutoRefreshFailed));

    public static string DockerNotRunning => Get(nameof(DockerNotRunning));

    public static string DockerNotInstalled => Get(nameof(DockerNotInstalled));

    public static string DockerStatisticsHidden => Get(nameof(DockerStatisticsHidden));

    public static string PackagesTabHeader => Get(nameof(PackagesTabHeader));

    public static string PackagesSourcesHeader => Get(nameof(PackagesSourcesHeader));

    public static string PackagesDeploymentsHeader => Get(nameof(PackagesDeploymentsHeader));

    public static string PackagesFetch => Get(nameof(PackagesFetch));

    public static string PackagesFetchAll => Get(nameof(PackagesFetchAll));

    public static string PackagesUpdate => Get(nameof(PackagesUpdate));

    public static string PackagesDeploy => Get(nameof(PackagesDeploy));

    public static string PackagesRollback => Get(nameof(PackagesRollback));

    public static string PackagesCancel => Get(nameof(PackagesCancel));

    public static string PackagesConfirm => Get(nameof(PackagesConfirm));

    public static string PackagesForce => Get(nameof(PackagesForce));

    public static string PackagesRefresh => Get(nameof(PackagesRefresh));

    public static string PackagesCloseReport => Get(nameof(PackagesCloseReport));

    public static string PackagesReportHeader => Get(nameof(PackagesReportHeader));

    public static string PackagesEmpty => Get(nameof(PackagesEmpty));

    public static string PackagesRootMissing => Get(nameof(PackagesRootMissing));

    public static string PackagesSourceLabel => Get(nameof(PackagesSourceLabel));

    public static string PackagesInstallDirLabel => Get(nameof(PackagesInstallDirLabel));

    public static string PackagesDeployedLabel => Get(nameof(PackagesDeployedLabel));

    public static string PackagesFetchedLabel => Get(nameof(PackagesFetchedLabel));

    public static string PackagesNewer => Get(nameof(PackagesNewer));

    public static string PackagesNeedsRollback => Get(nameof(PackagesNeedsRollback));

    public static string PackagesNotFetched => Get(nameof(PackagesNotFetched));

    public static string PackagesFolderMissing => Get(nameof(PackagesFolderMissing));

    /// <summary>Format with arguments: time.</summary>
    public static string PackagesFetchedAt => Get(nameof(PackagesFetchedAt));

    public static string PackagesNoValue => Get(nameof(PackagesNoValue));

    public static string PackagesOperationRunning => Get(nameof(PackagesOperationRunning));

    /// <summary>Format with arguments: error.</summary>
    public static string PackagesOperationFailed => Get(nameof(PackagesOperationFailed));

    /// <summary>Format with arguments: error.</summary>
    public static string PackagesLoadFailed => Get(nameof(PackagesLoadFailed));

    /// <summary>Format with arguments: deployment name.</summary>
    public static string PackagesConfirmDeploy => Get(nameof(PackagesConfirmDeploy));

    /// <summary>Format with arguments: deployment name.</summary>
    public static string PackagesConfirmUpdate => Get(nameof(PackagesConfirmUpdate));

    /// <summary>Format with arguments: deployment name.</summary>
    public static string PackagesConfirmRollback => Get(nameof(PackagesConfirmRollback));

    public static string PackagesConfirmServices => Get(nameof(PackagesConfirmServices));

    public static string PackagesConfirmNoServices => Get(nameof(PackagesConfirmNoServices));

    /// <summary>Format with arguments: command line.</summary>
    public static string PackagesConfirmCommand => Get(nameof(PackagesConfirmCommand));

    /// <summary>Format with arguments: folder.</summary>
    public static string PackagesConfirmInstallDir => Get(nameof(PackagesConfirmInstallDir));

    /// <summary>Format with arguments: source location.</summary>
    public static string PackagesConfirmSource => Get(nameof(PackagesConfirmSource));

    /// <summary>Format with arguments: fetched version, source location.</summary>
    public static string PackagesConfirmFetchedPackage => Get(nameof(PackagesConfirmFetchedPackage));

    /// <summary>Format with arguments: process names.</summary>
    public static string PackagesConfirmClose => Get(nameof(PackagesConfirmClose));
    public static string PackagesConfirmKill => Get(nameof(PackagesConfirmKill));

    public static string PackagesConfirmationOutdated => Get(nameof(PackagesConfirmationOutdated));

    public static string PackagesConfirmForce => Get(nameof(PackagesConfirmForce));

    /// <summary>Format with arguments: operation, item name.</summary>
    public static string ReportTitle => Get(nameof(ReportTitle));

    public static string ReportErrorsHeader => Get(nameof(ReportErrorsHeader));

    public static string ReportWarningsHeader => Get(nameof(ReportWarningsHeader));

    public static string ReportStepsHeader => Get(nameof(ReportStepsHeader));

    public static string ReportDifferencesHeader => Get(nameof(ReportDifferencesHeader));

    public static string ReportOutputHeader => Get(nameof(ReportOutputHeader));

    /// <summary>Format with arguments: result, step, seconds.</summary>
    public static string ReportStepLine => Get(nameof(ReportStepLine));

    /// <summary>Format with arguments: relative path, package file, installed file.</summary>
    public static string ReportDifferenceHeader => Get(nameof(ReportDifferenceHeader));

    public static string ReportDifferenceBinary => Get(nameof(ReportDifferenceBinary));

    public static string ReportDifferenceTruncated => Get(nameof(ReportDifferenceTruncated));

    public static string UpdateBlockedByOperation => Get(nameof(UpdateBlockedByOperation));

    public static string CloseWhileRunningQuestion => Get(nameof(CloseWhileRunningQuestion));

    public static string CloseWhenFinished => Get(nameof(CloseWhenFinished));

    public static string CloseKeepOpen => Get(nameof(CloseKeepOpen));

    public static string ClosePending => Get(nameof(ClosePending));

    public static string Status_Success => Get(nameof(Status_Success));

    public static string Status_NoChange => Get(nameof(Status_NoChange));

    public static string Status_Warning => Get(nameof(Status_Warning));

    public static string Status_Failed => Get(nameof(Status_Failed));

    public static string Status_RolledBack => Get(nameof(Status_RolledBack));

    public static string StepResult_Success => Get(nameof(StepResult_Success));

    public static string StepResult_Skipped => Get(nameof(StepResult_Skipped));

    public static string StepResult_Warning => Get(nameof(StepResult_Warning));

    public static string StepResult_Failed => Get(nameof(StepResult_Failed));

    public static string Message_cancelled => Get(nameof(Message_cancelled));

    /// <summary>Format with arguments: file count.</summary>
    public static string ConfigConfirmDeleteTitle => Get(nameof(ConfigConfirmDeleteTitle));

    /// <summary>Format with arguments: file count.</summary>
    public static string ConfigConfirmDeleteProfileCount => Get(nameof(ConfigConfirmDeleteProfileCount));

    /// <summary>Format with arguments: path.</summary>
    public static string ConfigConfirmDeleteProfileLine => Get(nameof(ConfigConfirmDeleteProfileLine));

    public static string ConfigConfirmDelete => Get(nameof(ConfigConfirmDelete));

    public static string ConfigCancelDelete => Get(nameof(ConfigCancelDelete));

    /// <summary>A text looked up by a key built at run time (report codes); null when there is none.</summary>
    public static string? Find(string name) => Manager.GetString(name, CultureInfo.CurrentUICulture);

    private static string Get(string name) =>
        Manager.GetString(name, CultureInfo.CurrentUICulture) ?? $"[{name}]";
}
