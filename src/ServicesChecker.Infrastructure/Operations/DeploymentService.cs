using System.Diagnostics;
using System.Globalization;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;

namespace ServicesChecker.Infrastructure.Operations;

/// <summary>
/// Deployment as an overlay copy with a backup, rollback and the "update" action (spec 5.3 - 5.5).
/// <para>
/// Order of a deployment: (1) locks <c>deployment:</c> and <c>source:</c>; (2) validation of everything, a pending
/// latest backup refuses; (3) same identity as the last successful deployment, still installed by a successful run →
/// <c>NoChange</c>; (4) file list, empty → failure; (5) programs of <c>closeProcesses</c> running from the install
/// directory closed (killed after a timeout), a failure ends the run; then services stopped in order (kill and a grace
/// period after a timeout), a failure (also an unexpected error) starts again what this run stopped; (6) backup written completely and registered as pending before the first write to the installation
/// (reused when the previous run of the same package failed in its command); (7) overlay copy and removal of files of
/// the previous manifest gone from the package; (8) compared files; a failure in 7 or 8 restores from the backup
/// (<c>RolledBack</c>), a failed restore leaves services stopped and the backup pending; (9) manifest, installed
/// identity and complete backup saved; (10) post-deploy command, a failure leaves services stopped; (11) services
/// started in reverse order; (12) endpoints checked; (13) identity saved as deployed, retention of complete backups.
/// </para>
/// <para>
/// Cancellation is honoured until step 5 starts; from then on the operation finishes in a consistent state. All work
/// runs on a thread-pool thread and nothing is written to standard output.
/// </para>
/// </summary>
public sealed class DeploymentService : IDeploymentService
{
    private const int MaxEndpointAnswerLength = 500;

    private readonly IMergedConfigurationService _configuration;
    private readonly IOperationLock _operationLock;
    private readonly IDeployStateStore _stateStore;
    private readonly IOperationLog _operationLog;
    private readonly IPackageFetchService _fetchService;
    private readonly IWindowsServiceManager _services;
    private readonly IProcessRunner _processes;
    private readonly IRestEndpointChecker _endpoints;
    private readonly TimeProvider _timeProvider;
    private readonly DeploymentOptions _options;

    public DeploymentService(
        IMergedConfigurationService configuration,
        IOperationLock operationLock,
        IDeployStateStore stateStore,
        IOperationLog operationLog,
        IPackageFetchService fetchService,
        IWindowsServiceManager serviceManager,
        IProcessRunner processRunner,
        IRestEndpointChecker endpointChecker,
        TimeProvider timeProvider,
        DeploymentOptions options)
    {
        _configuration = configuration;
        _operationLock = operationLock;
        _stateStore = stateStore;
        _operationLog = operationLog;
        _fetchService = fetchService;
        _services = serviceManager;
        _processes = processRunner;
        _endpoints = endpointChecker;
        _timeProvider = timeProvider;
        _options = options;
    }

    public Task<OperationReport> DeployAsync(
        string deploymentName, bool force = false, string? expectedPackage = null,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deploymentName);
        return Task.Run(() => RunAsync(DeploymentCodes.DeployOperation, deploymentName, progress,
            run => DeployAsync(run, deploymentName, force, expectedPackage, cancellationToken), cancellationToken));
    }

    public Task<OperationReport> RollbackAsync(
        string deploymentName, IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deploymentName);
        return Task.Run(() => RunAsync(DeploymentCodes.RollbackOperation, deploymentName, progress,
            run => RollbackAsync(run, deploymentName, cancellationToken), cancellationToken));
    }

    public Task<OperationReport> UpdateAsync(
        string deploymentName, bool force = false, IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deploymentName);
        return Task.Run(() => RunAsync(DeploymentCodes.UpdateOperation, deploymentName, progress,
            run => UpdateAsync(run, deploymentName, force, progress, cancellationToken), cancellationToken));
    }

    public async Task<DeploymentInfo?> GetInfoAsync(string deploymentName, CancellationToken cancellationToken = default)
    {
        var configuration = await _configuration.GetAsync(cancellationToken: cancellationToken);
        var deployment = FindDeployment(configuration, deploymentName);
        if (deployment is null)
            return null;

        var state = (await _stateStore.ReadAsync(cancellationToken)).State;
        state.Deployments.TryGetValue(deployment.Name, out var deployed);
        state.Sources.TryGetValue(deployment.From, out var fetched);
        var newer = fetched?.FetchedAt is not null && !IsDeployed(fetched.Identity, deployed);
        return new DeploymentInfo(
            deployment.Name, deployment.From,
            deployed?.DeployedIdentity, deployed?.DeployedVersion, deployed?.DeployedAt,
            deployed?.InstalledVersion, deployed?.InstalledSucceeded ?? false,
            fetched?.Identity, fetched?.Version, fetched?.FetchedAt,
            newer,
            deployed?.Backups.LastOrDefault()?.Status == BackupStatus.Pending,
            deployed?.Backups.Count ?? 0,
            fetched?.FetchId);
    }

    private async Task<OperationReport> RunAsync(
        string operation, string name, IProgress<OperationProgress>? progress, Func<OperationRun, Task> body, CancellationToken cancellationToken)
    {
        var run = new OperationRun(operation, name, progress, _timeProvider);
        try
        {
            await body(run);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Only possible before programs are closed and services stopped: later steps do not take the token.
            run.Fail(DeploymentCodes.Cancelled);
        }
        catch (Exception ex)
        {
            run.Fail(DeploymentCodes.UnexpectedError, ex.Message);
        }

        run.Report.FinishedAt = _timeProvider.GetLocalNow();
        await _operationLog.AppendAsync(run.Report);
        return run.Report;
    }

    // ---- operations -----------------------------------------------------------------------------------------

    private async Task DeployAsync(OperationRun run, string name, bool force, string? expectedPackage, CancellationToken cancellationToken)
    {
        var configuration = await _configuration.GetAsync(cancellationToken: cancellationToken);
        var target = Resolve(run, configuration, name, requireSource: true);
        if (target is null)
            return;

        using var held = Acquire(run, OperationScope.Deployment(target.Deployment.Name), OperationScope.Source(target.Source!.Name));
        if (held is null)
            return;
        await DeployLockedAsync(run, target, force, cancellationToken, expectedPackage);
    }

    /// <summary>
    /// Why the fetched package is not the confirmed one (<paramref name="expected"/>: its fetch id, empty when nothing
    /// was fetched); null when it is. A source without a state entry was never fetched, unless its folder exists (the
    /// state was lost); an entry without a fetch id, like such a folder, holds a package nothing records, which no
    /// confirmation matches.
    /// </summary>
    private static string? ConfirmedPackageError(SourceState? fetched, bool folderExists, string expected)
    {
        if (fetched is { FetchId: null } || (fetched is null && folderExists))
            return DeploymentCodes.PackageUnknown;
        return (fetched?.FetchId ?? string.Empty) == expected ? null : DeploymentCodes.PackageChanged;
    }

    private async Task UpdateAsync(
        OperationRun run, string name, bool force, IProgress<OperationProgress>? progress, CancellationToken cancellationToken)
    {
        var configuration = await _configuration.GetAsync(cancellationToken: cancellationToken);
        var target = Resolve(run, configuration, name, requireSource: true);
        if (target is null)
            return;

        // Both locks once for the whole action: the fetch runs under them instead of taking its own.
        using var held = Acquire(run, OperationScope.Deployment(target.Deployment.Name), OperationScope.Source(target.Source!.Name));
        if (held is null)
            return;

        var fetch = await _fetchService.FetchUnderLockAsync(target.Source.Name, held, force, progress, cancellationToken);
        run.Include(fetch.Report);
        if (fetch.Report.Status == OperationStatus.Failed)
        {
            run.Report.Status = OperationStatus.Failed;
            return;
        }

        await DeployLockedAsync(run, target, force, cancellationToken);

        // "Up to date" plus "already deployed" is no change; anything the fetch did or warned about counts.
        if (run.Report.Status == OperationStatus.NoChange && fetch.Report.Status != OperationStatus.NoChange)
            run.Report.Status = fetch.Report.Status == OperationStatus.Warning ? OperationStatus.Warning : OperationStatus.Success;
        else if (run.Report.Status == OperationStatus.Success && fetch.Report.Status == OperationStatus.Warning)
            run.Report.Status = OperationStatus.Warning;
    }

    private async Task RollbackAsync(OperationRun run, string name, CancellationToken cancellationToken)
    {
        var configuration = await _configuration.GetAsync(cancellationToken: cancellationToken);
        var target = Resolve(run, configuration, name, requireSource: false);
        if (target is null)
            return;

        using var held = Acquire(run, OperationScope.Deployment(target.Deployment.Name));
        if (held is null)
            return;

        var deployment = target.Deployment;
        run.Begin(DeploymentCodes.StepValidate);
        var read = await ReadStateAsync(run, cancellationToken);
        if (read is null)
            return;

        var errors = new List<OperationMessage>();
        ValidateInstallDir(deployment, errors);
        ValidateProcesses(deployment, errors);
        await ValidateServicesAsync(deployment, errors, cancellationToken);
        read.Deployments.TryGetValue(deployment.Name, out var state);
        var record = state?.Backups.LastOrDefault();
        BackupContent? content = null;
        if (record is null)
        {
            errors.Add(new OperationMessage(DeploymentCodes.NoBackup, deployment.Name));
        }
        else
        {
            content = target.Backups.Read(record.Directory, out var error);
            if (content is null)
                errors.Add(new OperationMessage(DeploymentCodes.BackupUnreadable, target.Backups.PathOf(record.Directory), error ?? string.Empty));
        }

        if (errors.Count > 0)
        {
            run.Fail(errors);
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!await CloseProcessesAsync(run, deployment) || await StopServicesAsync(run, deployment) is null)
            return;

        // No cancellation from here on: the operation must finish consistently.
        var failures = Restore(run, target, record!, content!);
        if (failures.Count > 0)
        {
            run.Fail(DeploymentCodes.RollbackFailed, [.. failures]);
            await MarkPendingAsync(run, deployment.Name, record!.Directory);
            return;
        }

        await SaveRestoredAsync(run, target, record!);
        await StartServicesAsync(run, Enumerable.Reverse(deployment.StopServices), deployment);
        await VerifyEndpointsAsync(run, deployment);
    }

    private async Task DeployLockedAsync(
        OperationRun run, DeploymentTarget target, bool force, CancellationToken cancellationToken, string? expectedPackage = null)
    {
        var deployment = target.Deployment;

        // (2) validation: nothing is changed before everything is known to be in place.
        run.Begin(DeploymentCodes.StepValidate);
        var read = await ReadStateAsync(run, cancellationToken);
        if (read is null)
            return;

        var errors = new List<OperationMessage>();
        ValidateInstallDir(deployment, errors);
        if (!Directory.Exists(target.PackageFolder))
            errors.Add(new OperationMessage(DeploymentCodes.SourceNotFetched, target.Source!.Name));
        ValidateProcesses(deployment, errors);
        await ValidateServicesAsync(deployment, errors, cancellationToken);
        if (deployment.PostDeploy is { } post && (!Path.IsPathFullyQualified(post.Command) || !File.Exists(post.Command)))
            errors.Add(new OperationMessage(DeploymentCodes.PostDeployCommandNotFound, post.Command));
        read.Deployments.TryGetValue(deployment.Name, out var state);
        if (state?.Backups.LastOrDefault()?.Status == BackupStatus.Pending)
            errors.Add(new OperationMessage(DeploymentCodes.UnfinishedDeployment, deployment.Name));
        read.Sources.TryGetValue(target.Source!.Name, out var fetched);
        if (expectedPackage is not null
            && ConfirmedPackageError(fetched, Directory.Exists(target.PackageFolder), expectedPackage) is { } packageError)
            errors.Add(new OperationMessage(packageError, target.Source.Name));
        if (errors.Count > 0)
        {
            run.Fail(errors);
            return;
        }

        // (3) the same package as the last successful deployment, still installed by a successful run; no identity
        // on either side means different.
        var identity = fetched?.Identity;
        var version = fetched?.Version;
        if (!force && IsDeployed(identity, state))
        {
            run.Begin(DeploymentCodes.StepAlreadyDeployed, version ?? string.Empty);
            run.Finish(StepResult.Skipped);
            run.Report.Status = OperationStatus.NoChange;
            return;
        }

        // (4) files to copy and to compare.
        run.Begin(DeploymentCodes.StepListFiles);
        DeploymentFileList files;
        try
        {
            files = DeploymentFiles.List(target.PackageFolder, deployment);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            run.Fail(PackageFetchCodes.SourceUnavailable, target.PackageFolder, ex.Message);
            return;
        }

        if (files.Copy.Count == 0)
        {
            run.Fail(DeploymentCodes.NoFilesToDeploy, target.PackageFolder);
            return;
        }

        run.Finish(StepResult.Success, Count(files.Copy.Count), Count(files.Compare.Count));

        // The last point where cancellation is honoured.
        cancellationToken.ThrowIfCancellationRequested();

        // (5) programs, then services.
        if (!await CloseProcessesAsync(run, deployment))
            return;
        var stopped = await StopServicesAsync(run, deployment);
        if (stopped is null)
            return;

        // (6) backup, registered as pending before the first write to the installation.
        var previousManifest = SafeManifest(state?.Manifest, deployment.InstallDir);
        var removed = previousManifest
            .Where(r => !files.All.Contains(r) && !DeploymentFiles.IsExcludedOrCompared(r, deployment))
            .Where(r => File.Exists(Path.Combine(deployment.InstallDir, r)))
            .ToList();
        var backup = await PrepareBackupAsync(run, target, files, removed, state, identity, previousManifest);
        if (backup is null)
        {
            await StartServicesAsync(run, Enumerable.Reverse(stopped), deployment);
            return;
        }

        if (backup.Reused)
            removed = removed.Where(r => target.Backups.HasFile(backup.Record.Directory, r)).ToList();

        // (7) + (8) copy, cleanup and compared files; a failure restores the backup.
        if (!CopyAndCompare(run, target, files, removed))
        {
            await RollBackCopyAsync(run, target, backup, stopped);
            return;
        }

        // (9) the installation now holds the new package. Until the state says so (manifest, backup complete) the
        // copy is not finished: a failed write is undone like a failed copy.
        if (!await SaveInstalledAsync(run, deployment.Name, identity, version, files.Copy, backup.Record.Directory))
        {
            await RollBackCopyAsync(run, target, backup, stopped);
            return;
        }

        // (10) post-deploy command; a failure leaves the services stopped.
        if (deployment.PostDeploy is { } command && !await RunPostDeployAsync(run, deployment, command))
            return;

        // (11) - (13)
        await StartServicesAsync(run, Enumerable.Reverse(deployment.StopServices), deployment);
        await VerifyEndpointsAsync(run, deployment);
        await SaveDeployedAsync(run, target, identity, version);
    }

    /// <summary>
    /// The copy failed or was not recorded: restores the backup, records the restored state and starts the stopped
    /// services; the result is "rolled back" with the reason already in the report.
    /// </summary>
    private async Task RollBackCopyAsync(OperationRun run, DeploymentTarget target, PreparedBackup backup, List<string> stopped)
    {
        var failures = Restore(run, target, backup.Record, backup.Content);
        if (failures.Count > 0)
        {
            // The backup is pending already: the next deployment refuses until a restore succeeds.
            run.Fail(DeploymentCodes.RollbackFailed, [.. failures]);
            return;
        }

        await SaveRestoredAsync(run, target, backup.Record);
        await StartServicesAsync(run, Enumerable.Reverse(stopped), target.Deployment);
        run.Report.Status = OperationStatus.RolledBack;
    }

    // ---- configuration, locks, validation ---------------------------------------------------------------------

    private sealed record DeploymentTarget(Deployment Deployment, PackageSource? Source, string PackageFolder, DeploymentBackups Backups);

    private static DeploymentTarget? Resolve(OperationRun run, MergedConfiguration configuration, string name, bool requireSource)
    {
        var deployment = FindDeployment(configuration, name);
        if (deployment is null)
        {
            run.Fail(DeploymentCodes.DeploymentNotFound, name);
            return null;
        }

        run.SetTarget(deployment.Name);
        if (configuration.PackagesRoot is not { } root)
        {
            run.Fail(DeploymentCodes.PackagesRootNotSet);
            return null;
        }

        var source = configuration.PackageSources
            .Select(s => s.Item)
            .FirstOrDefault(s => string.Equals(s.Name, deployment.From, StringComparison.OrdinalIgnoreCase));
        if (source is null && requireSource)
        {
            run.Fail(DeploymentCodes.SourceNotFound, deployment.From);
            return null;
        }

        var packageFolder = string.Empty;
        if (source is not null)
        {
            if (PackageFetchService.ResolveTarget(root, source.Target) is not { } folder)
            {
                if (requireSource)
                {
                    run.Fail(DeploymentCodes.TargetOutsideRoot, source.Target);
                    return null;
                }
            }
            else
            {
                packageFolder = folder;
            }
        }

        var backups = DeploymentBackups.For(root, deployment.Name);
        if (backups is null)
        {
            run.Fail(DeploymentCodes.BackupFailed, "the backup directory is not a plain directory under the working folder");
            return null;
        }

        return new DeploymentTarget(deployment, source, packageFolder, backups);
    }

    private static Deployment? FindDeployment(MergedConfiguration configuration, string name) =>
        configuration.Deployments
            .Select(d => d.Item)
            .FirstOrDefault(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));

    private IOperationLockHandle? Acquire(OperationRun run, params OperationScope[] scopes)
    {
        var acquired = _operationLock.TryAcquire(scopes);
        if (acquired.Acquired)
            return acquired.Handle;
        run.Fail(acquired.Error!);
        return null;
    }

    /// <summary>The state, or null (the run failed) when it cannot be read: without it a pending backup could be missed.</summary>
    private async Task<DeployState?> ReadStateAsync(OperationRun run, CancellationToken cancellationToken)
    {
        var read = await _stateStore.ReadAsync(cancellationToken);
        if (read.Warnings.FirstOrDefault(w => w.Code == OperationCodes.StateUnreadable) is { } unreadable)
        {
            run.Fail(unreadable);
            return null;
        }

        run.AddWarnings(read.Warnings);
        return read.State;
    }

    private static void ValidateInstallDir(Deployment deployment, List<OperationMessage> errors)
    {
        if (!Path.IsPathFullyQualified(deployment.InstallDir) || !Directory.Exists(deployment.InstallDir))
            errors.Add(new OperationMessage(DeploymentCodes.InstallDirNotFound, deployment.InstallDir));
    }

    /// <summary>Programs to close that this process has no rights to close; a missing install directory is an error already.</summary>
    private void ValidateProcesses(Deployment deployment, List<OperationMessage> errors)
    {
        if (deployment.CloseProcesses.Count == 0 || !Directory.Exists(deployment.InstallDir))
            return;
        errors.AddRange(_processes.FindUnclosable(deployment.CloseProcesses, deployment.InstallDir)
            .Select(name => new OperationMessage(DeploymentCodes.ProcessAccessDenied, name)));
    }

    private async Task ValidateServicesAsync(Deployment deployment, List<OperationMessage> errors, CancellationToken cancellationToken)
    {
        foreach (var service in deployment.StopServices)
        {
            var check = await _services.CheckControlAsync(service, cancellationToken);
            if (!check.Succeeded)
                errors.Add(ServiceError(service, check));
        }
    }

    private static OperationMessage ServiceError(string service, ServiceControlResult result) => result.Outcome switch
    {
        ServiceControlOutcome.NotFound => new OperationMessage(DeploymentCodes.ServiceNotFound, service),
        ServiceControlOutcome.AccessDenied => new OperationMessage(DeploymentCodes.AdminRightsRequired, service),
        ServiceControlOutcome.Timeout => new OperationMessage(DeploymentCodes.ServiceStopTimeout, service),
        _ => new OperationMessage(DeploymentCodes.ServiceControlFailed, service, result.Message ?? result.Outcome.ToString())
    };

    private static bool SameIdentity(string? first, string? second) =>
        first is not null && second is not null && string.Equals(first, second, StringComparison.Ordinal);

    /// <summary>
    /// "Already deployed" (spec 5.3 step 2): the package is the last successfully deployed one and the installation
    /// still holds it from a successful run. After a failed run of another package the installation holds that
    /// package's files (and its services may be stopped), so the last successful one counts as not deployed.
    /// </summary>
    private static bool IsDeployed(string? identity, DeploymentState? state) =>
        state is { InstalledSucceeded: true }
        && SameIdentity(identity, state.DeployedIdentity)
        && SameIdentity(identity, state.InstalledIdentity);

    /// <summary>Manifest entries that point into the installation (the state file may have been edited by hand).</summary>
    private static List<string> SafeManifest(IEnumerable<string>? manifest, string installDir) =>
        (manifest ?? [])
            .Where(r => DeploymentFiles.Under(installDir, r) is not null)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    // ---- programs and services -------------------------------------------------------------------------------

    /// <summary>
    /// Closes the programs of <c>closeProcesses</c> that run from the install directory. False after a failure, when
    /// nothing but the programs was touched. They are not started again, whatever the operation ends with.
    /// </summary>
    private async Task<bool> CloseProcessesAsync(OperationRun run, Deployment deployment)
    {
        if (deployment.CloseProcesses.Count == 0)
            return true;

        run.Begin(DeploymentCodes.StepCloseProcesses, [.. deployment.CloseProcesses]);
        ProcessCloseResult result;
        try
        {
            result = await _processes.CloseAsync(
                deployment.CloseProcesses, deployment.InstallDir, _options.CloseTimeout, CancellationToken.None);
        }
        catch (Exception ex)
        {
            result = new ProcessCloseResult(0, 0, [], [], ex.Message);
        }

        if (!result.Succeeded)
        {
            Finish(StepResult.Failed);
            run.Fail([
                .. result.AccessDenied.Select(name => new OperationMessage(DeploymentCodes.ProcessAccessDenied, name)),
                .. result.StillRunning.Select(name => new OperationMessage(DeploymentCodes.ProcessNotClosed, name)),
                .. result.Error is { } error ? new[] { new OperationMessage(DeploymentCodes.UnexpectedError, error) } : []
            ]);
            return false;
        }

        Finish(result.Closed + result.Killed > 0 ? StepResult.Success : StepResult.Skipped);
        return true;

        void Finish(StepResult step) =>
            run.Finish(step, [.. deployment.CloseProcesses, Count(result.Closed), Count(result.Killed)]);
    }

    /// <summary>
    /// Stops the services in order; after a timeout kills the processes of <c>killOnStopTimeout</c> and waits the grace
    /// period. Returns the services this run stopped (not the ones already stopped), or null after a failure (an
    /// unexpected error of the service manager or the kill included), when the services stopped so far are running again.
    /// </summary>
    private async Task<List<string>?> StopServicesAsync(OperationRun run, Deployment deployment)
    {
        // Read before the first stop, which also stops the services that depend on that one.
        var stoppedBefore = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var service in deployment.StopServices)
        {
            if (await IsStoppedAsync(service))
                stoppedBefore.Add(service);
        }

        foreach (var service in deployment.StopServices)
        {
            run.Begin(DeploymentCodes.StepStopService, service);
            ServiceControlResult result;
            try
            {
                result = await StopServiceAsync(run, service, deployment);
            }
            catch (Exception ex)
            {
                // Nothing after this point would start the services this run stopped.
                result = new ServiceControlResult(ServiceControlOutcome.Failed, ex.Message);
            }

            if (!result.Succeeded)
            {
                run.Fail(ServiceError(service, result));
                // Also the failed one, when only its process still runs, and later ones that depend on a stopped one.
                var stopped = new List<string>();
                foreach (var candidate in deployment.StopServices)
                {
                    if (!stoppedBefore.Contains(candidate) && await IsStoppedAsync(candidate))
                        stopped.Add(candidate);
                }

                await StartServicesAsync(run, Enumerable.Reverse(stopped), deployment);
                return null;
            }

            run.Finish(StepResult.Success);
        }

        return [.. deployment.StopServices.Where(s => !stoppedBefore.Contains(s))];
    }

    /// <summary>Whether the service is known to be stopped; false when its status cannot be read.</summary>
    private async Task<bool> IsStoppedAsync(string service)
    {
        try
        {
            return await _services.GetStatusAsync(service, CancellationToken.None) == ServiceStatus.Stopped;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async Task<ServiceControlResult> StopServiceAsync(OperationRun run, string service, Deployment deployment)
    {
        var result = await _services.TryStopAsync(service, TimeSpan.FromSeconds(deployment.StopTimeoutSeconds), CancellationToken.None);
        if (result.Outcome != ServiceControlOutcome.Timeout || deployment.KillOnStopTimeout.Count == 0)
            return result;

        run.Finish(StepResult.Warning);
        run.Begin(DeploymentCodes.StepKillProcesses, [.. deployment.KillOnStopTimeout]);
        var killed = 0;
        foreach (var process in deployment.KillOnStopTimeout)
            killed += await _processes.KillByNameAsync(process, CancellationToken.None);
        run.Finish(StepResult.Success, [.. deployment.KillOnStopTimeout, Count(killed)]);

        run.Begin(DeploymentCodes.StepStopService, service);
        return await _services.TryStopAsync(service, _options.KillGracePeriod, CancellationToken.None);
    }

    /// <summary>
    /// Starts services in the given order; one that does not run in time, or whose start fails with an unexpected
    /// error, is a warning and the next ones are still started.
    /// </summary>
    private async Task StartServicesAsync(OperationRun run, IEnumerable<string> services, Deployment deployment)
    {
        foreach (var service in services.ToList())
        {
            run.Begin(DeploymentCodes.StepStartService, service);
            ServiceControlResult result;
            try
            {
                result = await _services.TryStartAsync(service, TimeSpan.FromSeconds(deployment.StartTimeoutSeconds), CancellationToken.None);
            }
            catch (Exception ex)
            {
                result = new ServiceControlResult(ServiceControlOutcome.Failed, ex.Message);
            }

            if (result.Succeeded)
            {
                run.Finish(StepResult.Success);
                continue;
            }

            run.Finish(StepResult.Warning);
            run.Warn(DeploymentCodes.ServiceNotStarted, service, result.Message ?? result.Outcome.ToString());
        }
    }

    private async Task VerifyEndpointsAsync(OperationRun run, Deployment deployment)
    {
        var timeout = TimeSpan.FromSeconds(deployment.VerifyTimeoutSeconds);
        foreach (var url in deployment.VerifyEndpoints)
        {
            run.Begin(DeploymentCodes.StepVerifyEndpoint, url);
            var clock = Stopwatch.StartNew();
            string? lastAnswer = null;
            var available = false;
            while (true)
            {
                var (status, body) = await _endpoints.CheckHealthWithResponseAsync(url, CancellationToken.None);
                if (status == ServiceStatus.Available)
                {
                    available = true;
                    break;
                }

                lastAnswer = body is { Length: > 0 } ? body : status.ToString();
                var left = timeout - clock.Elapsed;
                if (left <= TimeSpan.Zero)
                    break;
                await Task.Delay(left < _options.VerifyRetryInterval ? left : _options.VerifyRetryInterval, CancellationToken.None);
            }

            if (available)
            {
                run.Finish(StepResult.Success);
                continue;
            }

            run.Finish(StepResult.Warning);
            var answer = lastAnswer ?? string.Empty;
            run.Warn(DeploymentCodes.EndpointNotResponding, url,
                answer.Length > MaxEndpointAnswerLength ? answer[..MaxEndpointAnswerLength] : answer);
        }
    }

    // ---- backup, copy, restore -----------------------------------------------------------------------------

    private sealed record PreparedBackup(BackupRecord Record, BackupContent Content, bool Reused);

    private async Task<PreparedBackup?> PrepareBackupAsync(
        OperationRun run, DeploymentTarget target, DeploymentFileList files, List<string> removed, DeploymentState? state,
        string? identity, List<string> previousManifest)
    {
        var deployment = target.Deployment;

        // The previous run of this very package failed in its command: its backup still describes the installation
        // before that attempt, a new one would hold files of this package and lose the way back.
        if (identity is not null && state is { InstalledSucceeded: false } && state.InstalledIdentity == identity
            && state.Backups.LastOrDefault() is { Status: BackupStatus.Complete } last
            && target.Backups.Read(last.Directory, out _) is { } reusedContent)
        {
            run.Begin(DeploymentCodes.StepReuseBackup, target.Backups.PathOf(last.Directory));
            if (!await MarkPendingAsync(run, deployment.Name, last.Directory))
                return null;
            return new PreparedBackup(last, reusedContent, Reused: true);
        }

        var name = target.Backups.NewName(_timeProvider.GetUtcNow(), state?.Backups ?? []);
        run.Begin(DeploymentCodes.StepBackup, target.Backups.PathOf(name));
        var installDir = deployment.InstallDir;
        var overwritten = files.Copy.Where(r => File.Exists(Path.Combine(installDir, r))).ToList();
        var added = files.Copy.Concat(files.Compare).Where(r => !File.Exists(Path.Combine(installDir, r))).ToList();

        BackupContent content;
        try
        {
            if (!target.Backups.IsPlainDirectory())
                throw new IOException("the backup directory is not a plain directory under the working folder");
            content = await target.Backups.CreateAsync(name, installDir, overwritten, added, removed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            run.Fail(DeploymentCodes.BackupFailed, ex.Message);
            return null;
        }

        var record = new BackupRecord
        {
            Directory = name,
            CreatedAt = _timeProvider.GetLocalNow(),
            Status = BackupStatus.Pending,
            PreviousIdentity = state?.InstalledIdentity,
            PreviousVersion = state?.InstalledVersion,
            PreviousSucceeded = state?.InstalledSucceeded ?? false,
            PreviousManifest = previousManifest
        };
        var saved = await _stateStore.UpdateAsync(current =>
        {
            Entry(current, deployment.Name).Backups.Add(record);
            return current;
        }, CancellationToken.None);
        if (!saved.Saved)
        {
            target.Backups.Remove(name, out _);
            run.Fail(saved.Error ?? new OperationMessage(OperationCodes.StateNotSaved, "unknown reason"));
            return null;
        }

        run.Finish(StepResult.Success);
        return new PreparedBackup(record, content, Reused: false);
    }

    /// <summary>Overlay copy, removal of files gone from the package and the compared files. False after a failure.</summary>
    private bool CopyAndCompare(OperationRun run, DeploymentTarget target, DeploymentFileList files, List<string> removed)
    {
        var installDir = target.Deployment.InstallDir;
        var current = string.Empty;
        try
        {
            run.Begin(DeploymentCodes.StepCopyFiles, installDir);
            var total = Count(files.Copy.Count);
            for (var i = 0; i < files.Copy.Count; i++)
            {
                current = files.Copy[i];
                DeploymentFiles.CopyOver(Path.Combine(target.PackageFolder, current), Path.Combine(installDir, current));
                run.Progress(DeploymentCodes.ProgressFile, current, Count(i + 1), total);
            }

            foreach (var relative in removed)
            {
                current = relative;
                var path = Path.Combine(installDir, relative);
                if (File.Exists(path))
                    DeploymentFiles.Delete(path);
            }

            run.Begin(DeploymentCodes.StepCompareFiles);
            var differences = 0;
            foreach (var relative in files.Compare)
            {
                current = relative;
                var package = Path.Combine(target.PackageFolder, relative);
                var installed = Path.Combine(installDir, relative);
                if (!File.Exists(installed))
                {
                    DeploymentFiles.CopyOver(package, installed);
                    continue;
                }

                if (DeploymentFiles.SameContent(package, installed))
                    continue;

                differences++;
                if (DeploymentFiles.LooksBinary(installed) || DeploymentFiles.LooksBinary(package))
                {
                    run.Report.FileDifferences.Add(new FileDifference(relative, package, installed, [], false, Binary: true));
                    continue;
                }

                var (lines, truncated) = LineDiff.Compute(
                    File.ReadAllLines(installed), File.ReadAllLines(package), _options.MaxDiffLines, _options.MaxDiffLineLength);
                run.Report.FileDifferences.Add(new FileDifference(relative, package, installed, lines, truncated));
            }

            run.Finish(differences > 0 ? StepResult.Warning : StepResult.Success, Count(differences));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            run.Finish(StepResult.Failed);
            run.Report.Errors.Add(new OperationMessage(DeploymentCodes.CopyFailed, current, ex.Message));
            return false;
        }
    }

    private static List<string> Restore(OperationRun run, DeploymentTarget target, BackupRecord record, BackupContent content)
    {
        run.Begin(DeploymentCodes.StepRestore, target.Backups.PathOf(record.Directory));
        var done = 0;
        var failures = target.Backups.Restore(record.Directory, content, target.Deployment.InstallDir,
            relative => run.Progress(DeploymentCodes.ProgressFile, relative, Count(++done), string.Empty));
        if (failures.Count == 0)
            run.Finish(StepResult.Success);
        return failures;
    }

    // ---- state ------------------------------------------------------------------------------------------------

    private static DeploymentState Entry(DeployState state, string name)
    {
        if (!state.Deployments.TryGetValue(name, out var entry))
        {
            entry = new DeploymentState();
            state.Deployments[name] = entry;
        }

        return entry;
    }

    private async Task<bool> MarkPendingAsync(OperationRun run, string name, string backup)
    {
        var saved = await _stateStore.UpdateAsync(state =>
        {
            foreach (var record in Entry(state, name).Backups.Where(b => b.Directory == backup))
                record.Status = BackupStatus.Pending;
            return state;
        }, CancellationToken.None);
        if (saved.Saved)
            return true;

        run.Fail(saved.Error ?? new OperationMessage(OperationCodes.StateNotSaved, "unknown reason"));
        return false;
    }

    /// <summary>
    /// (9) Manifest, installed identity (not yet successful) and the backup as complete; false (with the error in
    /// the report) when the state was not saved.
    /// </summary>
    private async Task<bool> SaveInstalledAsync(
        OperationRun run, string name, string? identity, string? version, IReadOnlyList<string> manifest, string backup)
    {
        run.Begin(DeploymentCodes.StepSaveInstalled);
        var saved = await _stateStore.UpdateAsync(state =>
        {
            var entry = Entry(state, name);
            entry.Manifest = [.. manifest];
            entry.InstalledIdentity = identity;
            entry.InstalledVersion = version;
            entry.InstalledSucceeded = false;
            foreach (var record in entry.Backups.Where(b => b.Directory == backup))
                record.Status = BackupStatus.Complete;
            return state;
        }, CancellationToken.None);
        if (saved.Saved)
            return FinishSave(run, saved);

        run.AddWarnings(saved.Warnings);
        run.Fail(saved.Error ?? new OperationMessage(OperationCodes.StateNotSaved, "unknown reason"));
        return false;
    }

    /// <summary>(13) The package as deployed, then retention of complete backups (a pending one is never removed).</summary>
    private async Task SaveDeployedAsync(OperationRun run, DeploymentTarget target, string? identity, string? version)
    {
        run.Begin(DeploymentCodes.StepSaveDeployed);
        var deployment = target.Deployment;
        var deployedAt = _timeProvider.GetLocalNow();
        var expired = new List<BackupRecord>();
        var saved = await _stateStore.UpdateAsync(state =>
        {
            expired.Clear();
            var entry = Entry(state, deployment.Name);
            entry.DeployedIdentity = identity;
            entry.DeployedVersion = version;
            entry.DeployedAt = deployedAt;
            entry.InstalledIdentity = identity;
            entry.InstalledVersion = version;
            entry.InstalledSucceeded = true;

            var complete = entry.Backups.Where(b => b.Status == BackupStatus.Complete).ToList();
            expired.AddRange(complete.Take(complete.Count - Math.Max(1, deployment.KeepBackups)));
            entry.Backups.RemoveAll(expired.Contains);
            return state;
        }, CancellationToken.None);
        if (!FinishSave(run, saved))
            return;

        foreach (var record in expired)
        {
            if (!target.Backups.Remove(record.Directory, out var error))
                run.AddWarnings([new OperationMessage(DeploymentCodes.BackupNotRemoved, target.Backups.PathOf(record.Directory), error ?? string.Empty)]);
        }
    }

    /// <summary>After a restore: the state the backup describes; the used backup is removed.</summary>
    private async Task SaveRestoredAsync(OperationRun run, DeploymentTarget target, BackupRecord backup)
    {
        run.Begin(DeploymentCodes.StepSaveRestored);
        var saved = await _stateStore.UpdateAsync(state =>
        {
            var entry = Entry(state, target.Deployment.Name);
            entry.InstalledIdentity = backup.PreviousIdentity;
            entry.InstalledVersion = backup.PreviousVersion;
            entry.InstalledSucceeded = backup.PreviousSucceeded;
            entry.Manifest = [.. backup.PreviousManifest];
            if (backup.PreviousSucceeded)
            {
                entry.DeployedIdentity = backup.PreviousIdentity;
                entry.DeployedVersion = backup.PreviousVersion;
            }
            else
            {
                entry.DeployedIdentity = null;
                entry.DeployedVersion = null;
                entry.DeployedAt = null;
            }

            entry.Backups.RemoveAll(b => b.Directory == backup.Directory);
            return state;
        }, CancellationToken.None);
        if (!FinishSave(run, saved))
            return;

        if (!target.Backups.Remove(backup.Directory, out var error))
            run.AddWarnings([new OperationMessage(DeploymentCodes.BackupNotRemoved, target.Backups.PathOf(backup.Directory), error ?? string.Empty)]);
    }

    private static bool FinishSave(OperationRun run, DeployStateUpdateResult saved)
    {
        run.AddWarnings(saved.Warnings);
        if (saved.Saved)
        {
            run.Finish(StepResult.Success);
            return true;
        }

        run.Finish(StepResult.Warning);
        run.Warn(saved.Error ?? new OperationMessage(OperationCodes.StateNotSaved, "unknown reason"));
        return false;
    }

    // ---- post-deploy command -----------------------------------------------------------------------------------

    private async Task<bool> RunPostDeployAsync(OperationRun run, Deployment deployment, PostDeployCommand command)
    {
        run.Begin(DeploymentCodes.StepPostDeploy, command.Command, command.Args ?? string.Empty);
        var result = await _processes.RunAsync(new CommandRequest(
            command.Command, command.Args, deployment.InstallDir, TimeSpan.FromSeconds(command.TimeoutSeconds),
            _options.MaxOutputLines, _options.MaxOutputLineLength),
            CancellationToken.None);
        run.Report.CommandOutput.AddRange(result.Output);

        if (result.StartError is not null)
            run.Fail(DeploymentCodes.PostDeployNotStarted, command.Command, result.StartError);
        else if (result.TimedOut)
            run.Fail(DeploymentCodes.PostDeployTimeout, Count(command.TimeoutSeconds));
        else if (result.ExitCode != 0)
            run.Fail(DeploymentCodes.PostDeployFailed, result.ExitCode is { } code ? Count(code) : string.Empty);
        else
        {
            run.Finish(StepResult.Success);
            return true;
        }

        return false;
    }

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
}
