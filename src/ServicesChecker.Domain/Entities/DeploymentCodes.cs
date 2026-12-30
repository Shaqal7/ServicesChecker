namespace ServicesChecker.Domain.Entities;

/// <summary>
/// Codes of operations, steps, progress events, errors and warnings of a deployment, a rollback and the
/// "update" action (spec 5.3 - 5.5). Arguments are listed with each code; texts are produced by the
/// presentation layer. Codes shared with the fetch (<see cref="PackageFetchCodes"/>) keep their meaning.
/// </summary>
public static class DeploymentCodes
{
    // Operations (OperationReport.Operation)

    public const string DeployOperation = "deploy";
    public const string RollbackOperation = "rollback";

    /// <summary>Fetch plus deploy under one lock; the report contains the steps of both.</summary>
    public const string UpdateOperation = "update";

    // Steps (also reported as progress when they start)

    /// <summary>Everything is checked before any change. No arguments.</summary>
    public const string StepValidate = "validate";

    /// <summary>The fetched package is the one deployed last; nothing is done. Arguments: displayed version.</summary>
    public const string StepAlreadyDeployed = "alreadyDeployed";

    /// <summary>The files to copy and to compare are listed. Recorded arguments: files to copy, files to compare.</summary>
    public const string StepListFiles = "listFiles";

    /// <summary>
    /// Programs of <c>closeProcesses</c> that run from the install directory are closed. Arguments: process names; when
    /// recorded, then the number closed and the number killed (skipped: none was running).
    /// </summary>
    public const string StepCloseProcesses = "closeProcesses";

    /// <summary>A service is stopped. Arguments: service name.</summary>
    public const string StepStopService = "stopService";

    /// <summary>Processes of <c>killOnStopTimeout</c> are killed after a stop timeout. Arguments: process names, then the number killed.</summary>
    public const string StepKillProcesses = "killProcesses";

    /// <summary>The backup is written and registered as pending. Arguments: backup directory.</summary>
    public const string StepBackup = "backup";

    /// <summary>The latest backup is reused (the previous run of the same package failed in its command). Arguments: backup directory.</summary>
    public const string StepReuseBackup = "reuseBackup";

    /// <summary>The package files are copied and files gone from the package are removed. Arguments: install directory.</summary>
    public const string StepCopyFiles = "copyFiles";

    /// <summary>Compared files are checked (copied when missing). Recorded arguments: number of differing files.</summary>
    public const string StepCompareFiles = "compareFiles";

    /// <summary>The installed package, its manifest and the complete backup are written to the state. No arguments.</summary>
    public const string StepSaveInstalled = "saveInstalled";

    /// <summary>The post-deploy command runs. Arguments: command, arguments.</summary>
    public const string StepPostDeploy = "postDeploy";

    /// <summary>A service is started. Arguments: service name.</summary>
    public const string StepStartService = "startService";

    /// <summary>An endpoint is checked. Arguments: address.</summary>
    public const string StepVerifyEndpoint = "verifyEndpoint";

    /// <summary>The package is recorded as deployed and old backups are removed. No arguments.</summary>
    public const string StepSaveDeployed = "saveDeployed";

    /// <summary>The installation is restored from a backup. Arguments: backup directory.</summary>
    public const string StepRestore = "restore";

    /// <summary>The state is set to what the backup describes and the backup is removed. No arguments.</summary>
    public const string StepSaveRestored = "saveRestored";

    // Progress only

    /// <summary>A file was copied or restored. Arguments: relative path, files done, files total.</summary>
    public const string ProgressFile = PackageFetchCodes.ProgressFile;

    // Errors

    /// <summary>The deployment is not in the merged configuration (missing or rejected). Arguments: deployment name.</summary>
    public const string DeploymentNotFound = "deploymentNotFound";

    /// <summary>The source named in <c>from</c> is not configured. Arguments: source name.</summary>
    public const string SourceNotFound = PackageFetchCodes.SourceNotFound;

    /// <summary>The working folder is not set. No arguments.</summary>
    public const string PackagesRootNotSet = PackageFetchCodes.PackagesRootNotSet;

    /// <summary>The source folder does not lie under the working folder. Arguments: target.</summary>
    public const string TargetOutsideRoot = PackageFetchCodes.TargetOutsideRoot;

    /// <summary>The install directory is not absolute or does not exist. Arguments: path.</summary>
    public const string InstallDirNotFound = "installDirNotFound";

    /// <summary>The source was never fetched (its folder is missing): fetch it first. Arguments: source name.</summary>
    public const string SourceNotFetched = "sourceNotFetched";

    /// <summary>
    /// The fetched package of the source is not the one the deployment was confirmed for (fetched again in the
    /// meantime): review it and confirm again. Arguments: source name.
    /// </summary>
    public const string PackageChanged = "packageChanged";

    /// <summary>
    /// The deploy state does not record which package the folder of the source holds (a fetch replaced it and did not
    /// save its state, or the state was lost), so it cannot be the confirmed one: fetch the source again. Arguments:
    /// source name.
    /// </summary>
    public const string PackageUnknown = "packageUnknown";

    /// <summary>
    /// A program of <c>closeProcesses</c> is running that this process may not close, or may not inspect to tell whether
    /// it runs from the install directory. Arguments: process name.
    /// </summary>
    public const string ProcessAccessDenied = "processAccessDenied";

    /// <summary>
    /// A program of <c>closeProcesses</c> still runs, or runs again, after it was closed; services and files are
    /// unchanged. Arguments: process name.
    /// </summary>
    public const string ProcessNotClosed = "processNotClosed";

    /// <summary>A service of <c>stopServices</c> does not exist. Arguments: service name.</summary>
    public const string ServiceNotFound = "serviceNotFound";

    /// <summary>Controlling a service needs administrator rights. Arguments: service name.</summary>
    public const string AdminRightsRequired = "adminRightsRequired";

    /// <summary>A service could not be controlled for another reason. Arguments: service name, reason.</summary>
    public const string ServiceControlFailed = "serviceControlFailed";

    /// <summary>A service did not stop, or its process did not end, in time (also after killing processes). Arguments: service name.</summary>
    public const string ServiceStopTimeout = "serviceStopTimeout";

    /// <summary>The post-deploy command does not exist or is not absolute. Arguments: command.</summary>
    public const string PostDeployCommandNotFound = "postDeployCommandNotFound";

    /// <summary>The latest backup is pending (an earlier run did not finish): restore first. Arguments: deployment name.</summary>
    public const string UnfinishedDeployment = "unfinishedDeployment";

    /// <summary>No file is left to copy after the exclusions. Arguments: package folder.</summary>
    public const string NoFilesToDeploy = "noFilesToDeploy";

    /// <summary>The backup could not be written; the installation is unchanged. Arguments: reason.</summary>
    public const string BackupFailed = "backupFailed";

    /// <summary>Copying into the installation failed (the run was rolled back). Arguments: relative path, reason.</summary>
    public const string CopyFailed = "copyFailed";

    /// <summary>
    /// Restoring from the backup left files that differ from the backup; services stay stopped and the backup
    /// stays pending. Arguments: the relative paths of the files not restored.
    /// </summary>
    public const string RollbackFailed = "rollbackFailed";

    /// <summary>The post-deploy command ended with a non-zero exit code. Arguments: exit code.</summary>
    public const string PostDeployFailed = "postDeployFailed";

    /// <summary>The post-deploy command ran out of time and was killed with its process tree. Arguments: timeout in seconds.</summary>
    public const string PostDeployTimeout = "postDeployTimeout";

    /// <summary>The post-deploy command could not be started. Arguments: command, reason.</summary>
    public const string PostDeployNotStarted = "postDeployNotStarted";

    /// <summary>There is no backup to restore. Arguments: deployment name.</summary>
    public const string NoBackup = "noBackup";

    /// <summary>The backup directory or its description cannot be read; nothing was changed. Arguments: backup directory, reason.</summary>
    public const string BackupUnreadable = "backupUnreadable";

    /// <summary>The operation was cancelled before programs were closed or services stopped; nothing was changed. No arguments.</summary>
    public const string Cancelled = PackageFetchCodes.Cancelled;

    /// <summary>An unexpected error ended the operation. Arguments: reason.</summary>
    public const string UnexpectedError = PackageFetchCodes.UnexpectedError;

    // Warnings

    /// <summary>A service did not reach Running in time. Arguments: service name, reason.</summary>
    public const string ServiceNotStarted = "serviceNotStarted";

    /// <summary>An endpoint gave no 2xx answer in time. Arguments: address, last answer (may be empty).</summary>
    public const string EndpointNotResponding = "endpointNotResponding";

    /// <summary>An old backup directory could not be removed. Arguments: path, reason.</summary>
    public const string BackupNotRemoved = "backupNotRemoved";
}
