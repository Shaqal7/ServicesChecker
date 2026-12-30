using System.Diagnostics;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.DependencyInjection;
using ServicesChecker.Infrastructure.Operations;
using ServicesChecker.Infrastructure.Services;
using ServicesChecker.Infrastructure.Tests.TestSupport;
using ServicesChecker.TestHelper;

namespace ServicesChecker.Infrastructure.Tests.Operations;

/// <summary>
/// Deployment, rollback and update on a real file system in a temporary directory, with real lock files,
/// deploy state, operation log, package fetch and processes (kill, post-deploy command). Windows services are
/// a test double (creating services needs administrator rights), endpoints a mock. Test names start with the
/// scenario of the plan they cover (S14 - S26, S35 - S39).
/// </summary>
public class DeploymentServiceTests : IDisposable
{
    private const string Url = "http://localhost:5000/live";
    private static readonly DateTime FirstBuild = new(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    private readonly TempAppDirectory _app = new();
    private readonly string _root;
    private readonly string _share;
    private readonly string _install;
    private readonly List<PackageSource> _sources = [];
    private readonly List<Deployment> _deployments = [];
    private readonly FakeServiceManager _services = new();
    private readonly Mock<IRestEndpointChecker> _endpoints = new();
    private readonly FixedTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.FromHours(1)));
    private readonly FileOperationLock _lock;
    private readonly JsonDeployStateStore _state;
    private readonly List<IDisposable> _cleanup = [];
    private int _builds;

    public DeploymentServiceTests()
    {
        _root = Path.Combine(_app.Path, "work");
        _share = Path.Combine(_app.Path, "share", "appB");
        _install = Path.Combine(_app.Path, "install", "AppB");
        Directory.CreateDirectory(_share);
        Directory.CreateDirectory(_install);
        _lock = new FileOperationLock(_app.FileSystem);
        _state = new JsonDeployStateStore(_app.FileSystem, new DeployStateStoreOptions { LockTimeout = TimeSpan.FromSeconds(30) });

        _services.Add("Svc A");
        _services.Add("Svc B");
        _endpoints
            .Setup(e => e.CheckHealthWithResponseAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ServiceStatus.Available, "ok"));

        _sources.Add(new PackageSource
        {
            Name = "App B", Source = _share, Pick = PackagePick.NewestFolder, Action = PackageAction.Copy, Target = "AppB"
        });
        _deployments.Add(new Deployment
        {
            Name = "App B", From = "App B", InstallDir = _install, StopServices = ["Svc A", "Svc B"], KeepBackups = 2
        });
    }

    private Deployment D => _deployments[0];

    public void Dispose()
    {
        foreach (var item in _cleanup)
            item.Dispose();
        foreach (var file in Directory.Exists(_app.Path) ? Directory.GetFiles(_app.Path, "*", SearchOption.AllDirectories) : [])
            File.SetAttributes(file, FileAttributes.Normal);
        _app.Dispose();
    }

    // ---- S14 full deployment ----------------------------------------------------------------------

    [Fact]
    public async Task S14_Deploy_FullDeployment_CopiesFilesStopsStartsServicesRunsCommandChecksEndpointAndSavesBackupAndManifest()
    {
        WriteInstall("app.dll", "v0");
        WriteInstall("local.txt", "local");
        var version = await PublishAndFetchAsync(("app.dll", "v1"), (@"bin\lib.dll", "lib v1"));
        D.PostDeploy = new PostDeployCommand { Command = Cmd, Args = "/c echo deployed> post.txt & echo command output" };
        D.VerifyEndpoints = [Url];

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        report.Operation.Should().Be(DeploymentCodes.DeployOperation);
        report.Target.Should().Be("App B");
        var install = Install();
        install["app.dll"].Should().Be("v1");
        install[@"bin\lib.dll"].Should().Be("lib v1");
        install["local.txt"].Should().Be("local");
        install["post.txt"].Should().StartWith("deployed", "the command runs in the install directory");
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B", "start:Svc B", "start:Svc A");
        report.CommandOutput.Should().Contain("command output");
        _endpoints.Verify(e => e.CheckHealthWithResponseAsync(Url, It.IsAny<CancellationToken>()), Times.AtLeastOnce);

        var state = await DeploymentStateAsync();
        state.Manifest.Should().BeEquivalentTo("app.dll", @"bin\lib.dll");
        state.DeployedVersion.Should().Be(version);
        state.DeployedIdentity.Should().NotBeNullOrEmpty();
        state.InstalledVersion.Should().Be(version);
        state.InstalledSucceeded.Should().BeTrue();
        state.Backups.Should().ContainSingle().Which.Status.Should().Be(BackupStatus.Complete);
        BackupDirectories().Should().ContainSingle();
        LoggedOperations().Should().Equal(DeploymentCodes.DeployOperation);
    }

    [Fact]
    public async Task Deploy_SeveralServices_StopsThemInOrderAndStartsThemInReverseOrder()
    {
        _services.Add("Svc C");
        D.StopServices = ["Svc C", "Svc A", "Svc B"];
        await PublishAndFetchAsync(("app.dll", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        _services.Calls.Should().Equal("stop:Svc C", "stop:Svc A", "stop:Svc B", "start:Svc B", "start:Svc A", "start:Svc C");
    }

    // ---- S15 validation before any change ---------------------------------------------------------

    [Fact]
    public async Task S15_Deploy_ServiceDoesNotExist_FailsBeforeAnyChange()
    {
        WriteInstall("app.dll", "v0");
        D.StopServices = ["Svc A", "Missing"];
        await PublishAndFetchAsync(("app.dll", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.ServiceNotFound, "Missing"));
        AssertNothingChanged(("app.dll", "v0"));
    }

    [Fact]
    public async Task S15_Deploy_NoRightsToControlAService_FailsWithAdminRightsRequiredBeforeAnyChange()
    {
        WriteInstall("app.dll", "v0");
        _services["Svc B"].Check = new ServiceControlResult(ServiceControlOutcome.AccessDenied, "access is denied");
        await PublishAndFetchAsync(("app.dll", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.AdminRightsRequired, "Svc B"));
        AssertNothingChanged(("app.dll", "v0"));
    }

    [Fact]
    public async Task Deploy_AccessDeniedWhenStopping_FailsWithAdminRightsRequiredAndRestartsStoppedServices()
    {
        WriteInstall("app.dll", "v0");
        _services["Svc B"].OnStop = () => new ServiceControlResult(ServiceControlOutcome.AccessDenied, "access is denied");
        await PublishAndFetchAsync(("app.dll", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.AdminRightsRequired, "Svc B"));
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B", "start:Svc A");
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["app.dll"] = "v0" });
    }

    [Fact]
    public async Task Deploy_PostDeployCommandMissing_FailsBeforeAnyChange()
    {
        WriteInstall("app.dll", "v0");
        D.PostDeploy = new PostDeployCommand { Command = Path.Combine(_app.Path, "missing.exe") };
        await PublishAndFetchAsync(("app.dll", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(e => e.Code == DeploymentCodes.PostDeployCommandNotFound);
        AssertNothingChanged(("app.dll", "v0"));
    }

    [Fact]
    public async Task Deploy_FetchedPackageChangedSinceTheConfirmation_FailsBeforeAnyChange()
    {
        WriteInstall("app.dll", "v0");
        await PublishAndFetchAsync(("app.dll", "v1"));
        var confirmed = await ConfirmedPackageAsync();
        await PublishAndFetchAsync(("app.dll", "v2"));

        var report = await CreateService().DeployAsync("App B", expectedPackage: confirmed);

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.PackageChanged, "App B"));
        AssertNothingChanged(("app.dll", "v0"));
    }

    [Fact]
    public async Task Deploy_NothingFetchedWhenConfirmedButFetchedSince_FailsBeforeAnyChange()
    {
        WriteInstall("app.dll", "v0");
        await PublishAndFetchAsync(("app.dll", "v1"));

        var report = await CreateService().DeployAsync("App B", expectedPackage: "");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.PackageChanged, "App B"));
        AssertNothingChanged(("app.dll", "v0"));
    }

    [Fact]
    public async Task Deploy_FetchedPackageIsTheConfirmedOne_Deploys()
    {
        await PublishAndFetchAsync(("app.dll", "v1"));
        var confirmed = await ConfirmedPackageAsync();

        var report = await CreateService().DeployAsync("App B", expectedPackage: confirmed);

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        Install()["app.dll"].Should().Be("v1");
    }

    [Fact]
    public async Task Deploy_WholeFolderFetchedAgainSinceTheConfirmation_FailsBeforeAnyChange()
    {
        _sources[0].Pick = PackagePick.WholeFolder;
        WriteInstall("app.dll", "v0");
        WriteFile(Path.Combine(_share, "app.dll"), "v1");
        (await FetchAsync()).Report.Status.Should().Be(OperationStatus.Success);
        var confirmed = await ConfirmedPackageAsync();
        WriteFile(Path.Combine(_share, "app.dll"), "v2 never confirmed");
        (await FetchAsync()).Report.Status.Should().Be(OperationStatus.Success);

        var report = await CreateService().DeployAsync("App B", expectedPackage: confirmed);

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.PackageChanged, "App B"));
        AssertNothingChanged(("app.dll", "v0"));
    }

    [Fact]
    public async Task Deploy_WholeFolderNothingFetchedWhenConfirmedButFetchedSince_FailsBeforeAnyChange()
    {
        _sources[0].Pick = PackagePick.WholeFolder;
        WriteInstall("app.dll", "v0");
        var confirmed = await ConfirmedPackageAsync();
        WriteFile(Path.Combine(_share, "app.dll"), "v1 never confirmed");
        (await FetchAsync()).Report.Status.Should().Be(OperationStatus.Success);

        var report = await CreateService().DeployAsync("App B", expectedPackage: confirmed);

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.PackageChanged, "App B"));
        AssertNothingChanged(("app.dll", "v0"));
    }

    [Fact]
    public async Task Deploy_WholeFolderFetchedPackageIsTheConfirmedOne_Deploys()
    {
        _sources[0].Pick = PackagePick.WholeFolder;
        WriteFile(Path.Combine(_share, "app.dll"), "v1");
        (await FetchAsync()).Report.Status.Should().Be(OperationStatus.Success);
        var confirmed = await ConfirmedPackageAsync();

        var report = await CreateService().DeployAsync("App B", expectedPackage: confirmed);

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        Install()["app.dll"].Should().Be("v1");
    }

    [Fact]
    public async Task Deploy_SourceFetchedAgainWithForceUnderTheSameIdentity_FailsBeforeAnyChange()
    {
        WriteInstall("app.dll", "v0");
        var version = await PublishAndFetchAsync(("app.dll", "v1"));
        var confirmed = await ConfirmedPackageAsync();
        var identity = (await CreateService().GetInfoAsync("App B"))!.FetchedIdentity;
        // Rebuilt in place: same folder, same number and size of files, other bytes.
        WriteFile(Path.Combine(_share, version, "app.dll"), "v9");
        var forced = await FetchAsync(force: true);
        forced.Report.Status.Should().Be(OperationStatus.Success);
        forced.Identity.Should().Be(identity, "the package identity cannot see a same-size rebuild");

        var report = await CreateService().DeployAsync("App B", expectedPackage: confirmed);

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.PackageChanged, "App B"));
        AssertNothingChanged(("app.dll", "v0"));
    }

    [Fact]
    public async Task Deploy_FetchReplacedThePackageButCouldNotSaveItsState_FailsBeforeAnyChange()
    {
        WriteInstall("app.dll", "v0");
        await PublishAndFetchAsync(("app.dll", "v1"));
        var confirmed = await ConfirmedPackageAsync();
        var v2 = Publish(("app.dll", "v2 never confirmed"));
        var state = new FailingStateStore(_state)
        {
            FailWhen = s => s.Sources.TryGetValue("App B", out var source) && source.Version == v2
        };
        var fetched = await FetchAsync(state: state);
        fetched.Report.Status.Should().Be(OperationStatus.Warning, "the package was replaced but its state not saved");
        File.ReadAllText(Path.Combine(_root, "AppB", "app.dll")).Should().Be("v2 never confirmed");

        var report = await CreateService().DeployAsync("App B", expectedPackage: confirmed);

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(e => e.Code == DeploymentCodes.PackageUnknown);
        AssertNothingChanged(("app.dll", "v0"));
    }

    [Fact]
    public async Task Deploy_ReplaceFailedAfterAnUnreadableStateRead_KeepsThePreviousFetchAndRefusesAnEmptyConfirmation()
    {
        WriteInstall("app.dll", "v0");
        await PublishAndFetchAsync(("app.dll", "v1"));
        var before = (await _state.ReadAsync()).State.Sources["App B"];
        Publish(("app.dll", "v2"));
        // The read at the start of the fetch times out on the state lock; the later writes get through.
        var state = new FailingStateStore(_state) { UnreadableNextRead = true };
        PackageFetchResult fetched;
        using (new FileStream(Path.Combine(_root, "AppB", "app.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            fetched = await FetchAsync(state: state);
        fetched.Report.Errors.Should().Contain(e => e.Code == PackageFetchCodes.ReplaceFailed);

        (await _state.ReadAsync()).State.Sources["App B"].Should().BeEquivalentTo(before, "the previous package is still in place");
        var report = await CreateService().DeployAsync("App B", expectedPackage: "");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.PackageChanged, "App B"));
        AssertNothingChanged(("app.dll", "v0"));
    }

    [Fact]
    public async Task Deploy_ReplaceFailedWithoutAKnownPreviousFetch_RefusesAnEmptyConfirmation()
    {
        WriteInstall("app.dll", "v0");
        await PublishAndFetchAsync(("app.dll", "v1"));
        File.WriteAllText(Path.Combine(_app.Path, "deploy-state.json"), "{ corrupted");
        Publish(("app.dll", "v2"));
        PackageFetchResult fetched;
        using (new FileStream(Path.Combine(_root, "AppB", "app.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            fetched = await FetchAsync();
        fetched.Report.Errors.Should().Contain(e => e.Code == PackageFetchCodes.ReplaceFailed);

        (await _state.ReadAsync()).State.Sources.Should().NotContainKey("App B", "the fetch leaves the state as it found it");
        var report = await CreateService().DeployAsync("App B", expectedPackage: "");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.PackageUnknown, "App B"));
        AssertNothingChanged(("app.dll", "v0"));
    }

    [Fact]
    public async Task Deploy_StateLostWhileAPackageIsFetched_RefusesAnEmptyConfirmation()
    {
        WriteInstall("app.dll", "v0");
        await PublishAndFetchAsync(("app.dll", "v1"));
        File.Delete(Path.Combine(_app.Path, "deploy-state.json"));

        var report = await CreateService().DeployAsync("App B", expectedPackage: "");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.PackageUnknown, "App B"));
        AssertNothingChanged(("app.dll", "v0"));
    }

    [Fact]
    public async Task Deploy_InstallDirMissing_FailsBeforeAnyChange()
    {
        D.InstallDir = Path.Combine(_app.Path, "install", "Missing");
        await PublishAndFetchAsync(("app.dll", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.InstallDirNotFound, D.InstallDir));
        _services.Calls.Should().BeEmpty();
        Directory.Exists(D.InstallDir).Should().BeFalse();
    }

    [Fact]
    public async Task Deploy_UnknownDeployment_Fails()
    {
        var report = await CreateService().DeployAsync("Nope");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.DeploymentNotFound, "Nope"));
    }

    [Fact]
    public async Task Deploy_CancelledBeforeServicesStop_ChangesNothing()
    {
        WriteInstall("app.dll", "v0");
        await PublishAndFetchAsync(("app.dll", "v1"));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var report = await CreateService().DeployAsync("App B", cancellationToken: cts.Token);

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.Cancelled));
        AssertNothingChanged(("app.dll", "v0"));
    }

    // ---- S16 services that do not stop -------------------------------------------------------------

    [Fact]
    public async Task S16_Deploy_ServiceDoesNotStopButItsProcessIsKilled_Succeeds()
    {
        var processName = $"sc-kill-{Guid.NewGuid():N}"[..20];
        var process = HelperProcess.StartNamed(processName, "wait", _app.Path);
        _cleanup.Add(process);
        (await process.ReadLineAsync()).Should().Be("READY");
        D.KillOnStopTimeout = [processName + ".exe"];
        // Ask the process itself: while this test holds a handle to it, Windows may still list it by name after it exited.
        _services["Svc B"].OnStop = () => process.HasExited
            ? null
            : new ServiceControlResult(ServiceControlOutcome.Timeout, "still running");
        await PublishAndFetchAsync(("app.dll", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        process.HasExited.Should().BeTrue();
        report.Steps.Should().Contain(s => s.Code == DeploymentCodes.StepKillProcesses && s.Arguments.Contains("1"));
        Install()["app.dll"].Should().Be("v1");
    }

    [Fact]
    public async Task S16_Deploy_ServiceDoesNotStopWithoutKillList_FailsRestartsStoppedServicesAndLeavesFiles()
    {
        WriteInstall("app.dll", "v0");
        _services["Svc B"].OnStop = () => new ServiceControlResult(ServiceControlOutcome.Timeout, "still running");
        await PublishAndFetchAsync(("app.dll", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.ServiceStopTimeout, "Svc B"));
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B", "start:Svc A");
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["app.dll"] = "v0" });
        BackupDirectories().Should().BeEmpty();
    }

    [Fact]
    public async Task S16_Deploy_ServiceStillRunningAfterKill_FailsAndRestartsStoppedServices()
    {
        D.KillOnStopTimeout = [$"sc-none-{Guid.NewGuid():N}"];
        _services["Svc B"].OnStop = () => new ServiceControlResult(ServiceControlOutcome.Timeout, "still running");
        await PublishAndFetchAsync(("app.dll", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.ServiceStopTimeout, "Svc B"));
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B", "stop:Svc B", "start:Svc A");
    }

    [Theory]
    [InlineData(ServiceStatus.Running, "stop:Svc A", "stop:Svc B", "start:Svc B", "start:Svc A")]
    [InlineData(ServiceStatus.Stopped, "stop:Svc A", "stop:Svc B", "start:Svc A")]
    public async Task Deploy_ServiceStopsButItsProcessDoesNotEnd_LeavesFilesAndStartsWhatThisRunStopped(
        ServiceStatus before, params string[] calls)
    {
        WriteInstall("app.dll", "v0");
        _services["Svc B"].Status = before;
        _services["Svc B"].OnStop = () =>
        {
            _services["Svc B"].Status = ServiceStatus.Stopped;
            return new ServiceControlResult(ServiceControlOutcome.Timeout, "its process still runs");
        };
        await PublishAndFetchAsync(("app.dll", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.ServiceStopTimeout, "Svc B"));
        _services.Calls.Should().Equal(calls);
        _services["Svc B"].Status.Should().Be(before);
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["app.dll"] = "v0" });
        BackupDirectories().Should().BeEmpty();
    }

    [Theory]
    [InlineData(ServiceControlOutcome.Success, "stop:Svc A", "stop:Svc B", "start:Svc B", "start:Svc A")]
    [InlineData(ServiceControlOutcome.Timeout, "stop:Svc A", "start:Svc B", "start:Svc A")]
    public async Task Deploy_StoppingAServiceStopsALaterOneTooAndTheRunFails_StartsBothAgain(
        ServiceControlOutcome firstStop, params string[] calls)
    {
        WriteInstall("app.dll", "v0");
        _services["Svc A"].OnStop = () =>
        {
            _services["Svc A"].Status = ServiceStatus.Stopped;
            _services["Svc B"].Status = ServiceStatus.Stopped;
            return new ServiceControlResult(firstStop);
        };
        await PublishAndFetchAsync(("app.dll", "v1"));

        OperationReport report;
        using (new FileStream(Path.Combine(_install, "app.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            report = await CreateService().DeployAsync("App B");

        report.Status.Should().BeOneOf(OperationStatus.Failed, OperationStatus.RolledBack);
        _services.Calls.Should().Equal(calls);
        _services["Svc B"].Status.Should().Be(ServiceStatus.Running);
    }

    [Fact]
    public async Task Deploy_UnexpectedErrorWhileStoppingAService_RestartsTheServicesStoppedSoFarAndLeavesFiles()
    {
        WriteInstall("app.dll", "v0");
        _services["Svc B"].OnStop = () => throw new InvalidOperationException("unexpected service error");
        await PublishAndFetchAsync(("app.dll", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.ServiceControlFailed, "Svc B", "unexpected service error"));
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B", "start:Svc A");
        _services["Svc A"].Status.Should().Be(ServiceStatus.Running);
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["app.dll"] = "v0" });
        BackupDirectories().Should().BeEmpty();
    }

    [Fact]
    public async Task Deploy_KillAfterStopTimeoutThrows_RestartsTheServicesStoppedSoFarAndLeavesFiles()
    {
        WriteInstall("app.dll", "v0");
        D.KillOnStopTimeout = ["app-b-host.exe"];
        _services["Svc B"].OnStop = () => new ServiceControlResult(ServiceControlOutcome.Timeout, "still running");
        var processes = new Mock<IProcessRunner>();
        processes
            .Setup(p => p.KillByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AggregateException("not all processes in the tree could be terminated"));
        await PublishAndFetchAsync(("app.dll", "v1"));

        var report = await CreateService(processes.Object).DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(e => e.Code == DeploymentCodes.ServiceControlFailed && e.Arguments[0] == "Svc B");
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B", "start:Svc A");
        _services["Svc A"].Status.Should().Be(ServiceStatus.Running);
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["app.dll"] = "v0" });
        BackupDirectories().Should().BeEmpty();
    }

    // ---- programs closed before the services are stopped (closeProcesses) ------------------------------

    [Fact]
    public async Task Deploy_ProgramOfTheInstallationIsRunning_ClosesItBeforeTheServicesAndReplacesItsFile()
    {
        var program = await StartProgramAsync("close");
        var runningAtStop = true;
        _services["Svc A"].OnStop = () =>
        {
            runningAtStop = !program.HasExited;
            return null;
        };
        await PublishAndFetchAsync(($@"bin\{program.Name}.exe", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        runningAtStop.Should().BeFalse("the program is closed before the first service is stopped");
        CloseStep(report).Should().BeEquivalentTo(new { Result = StepResult.Success, Arguments = new[] { D.CloseProcesses[0], "1", "0" } });
        File.ReadAllText(Path.Combine(_install, "bin", program.Name + ".exe")).Should().Be("v1");
    }

    [Fact]
    public async Task Deploy_ProgramNotConfiguredToClose_KeepsRunningAndTheCopyIsRolledBack()
    {
        var program = await StartProgramAsync("close");
        D.CloseProcesses = [];
        await PublishAndFetchAsync(($@"bin\{program.Name}.exe", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.RolledBack);
        report.Steps.Should().NotContain(s => s.Code == DeploymentCodes.StepCloseProcesses);
        program.HasExited.Should().BeFalse();
    }

    [Fact]
    public async Task Deploy_ProgramDoesNotCloseInTime_IsKilled()
    {
        var program = await StartProgramAsync("ignore");
        await PublishAndFetchAsync(($@"bin\{program.Name}.exe", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        program.HasExited.Should().BeTrue();
        CloseStep(report).Arguments.Should().Equal(D.CloseProcesses[0], "0", "1");
    }

    [Fact]
    public async Task Deploy_ProgramOfTheSameNameInAnotherFolder_KeepsRunning()
    {
        var program = await StartProgramAsync("close", _install + "_2");
        await PublishAndFetchAsync(("app.dll", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        program.HasExited.Should().BeFalse();
        CloseStep(report).Should().BeEquivalentTo(new { Result = StepResult.Skipped, Arguments = new[] { D.CloseProcesses[0], "0", "0" } });
    }

    [Theory]
    [InlineData(DeploymentCodes.DeployOperation)]
    [InlineData(DeploymentCodes.UpdateOperation)]
    public async Task Deploy_AlreadyDeployed_ClosesNothing(string operation)
    {
        await PublishAndFetchAsync(("app.dll", "v1"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        var program = await StartProgramAsync("close");

        var report = operation == DeploymentCodes.DeployOperation
            ? await CreateService().DeployAsync("App B")
            : await CreateService().UpdateAsync("App B");

        report.Status.Should().Be(OperationStatus.NoChange, Describe(report));
        program.HasExited.Should().BeFalse();
    }

    [Theory]
    [InlineData(DeploymentCodes.DeployOperation)]
    [InlineData(DeploymentCodes.RollbackOperation)]
    public async Task Operation_NoRightsToCloseAProgram_FailsBeforeAnyChange(string operation)
    {
        await DeployFirstVersionAndFetchTheNextAsync();
        D.CloseProcesses = ["AppA.exe"];
        var processes = new Mock<IProcessRunner>(MockBehavior.Strict);
        processes.Setup(p => p.FindUnclosable(D.CloseProcesses, _install)).Returns(["AppA.exe"]);

        var report = await RunAsync(operation, processes.Object);

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Equal(new OperationMessage(DeploymentCodes.ProcessAccessDenied, "AppA.exe"));
        AssertFirstVersionUntouched();
    }

    [Theory]
    [InlineData(DeploymentCodes.DeployOperation)]
    [InlineData(DeploymentCodes.RollbackOperation)]
    public async Task Operation_ProgramStillRunningAfterTheKill_FailsWithoutTouchingServicesOrFiles(string operation)
    {
        await DeployFirstVersionAndFetchTheNextAsync();
        D.CloseProcesses = ["AppA.exe", "AppC.exe"];
        var processes = ClosingProcesses();
        processes
            .Setup(p => p.CloseAsync(D.CloseProcesses, _install, It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessCloseResult(1, 0, [], ["AppC.exe"]));

        var report = await RunAsync(operation, processes.Object);

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Equal(new OperationMessage(DeploymentCodes.ProcessNotClosed, "AppC.exe"));
        CloseStep(report).Should().BeEquivalentTo(new { Result = StepResult.Failed, Arguments = new[] { "AppA.exe", "AppC.exe", "1", "0" } });
        AssertFirstVersionUntouched();
    }

    [Fact]
    public async Task Deploy_UnexpectedErrorWhileClosingAProgram_FailsWithoutTouchingServicesOrFiles()
    {
        await DeployFirstVersionAndFetchTheNextAsync();
        D.CloseProcesses = ["AppA.exe"];
        var processes = ClosingProcesses();
        processes
            .Setup(p => p.CloseAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("unexpected process error"));

        var report = await RunAsync(DeploymentCodes.DeployOperation, processes.Object);

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Equal(new OperationMessage(DeploymentCodes.UnexpectedError, "unexpected process error"));
        CloseStep(report).Arguments.Should().Equal("AppA.exe", "0", "0");
        AssertFirstVersionUntouched();
    }

    [Fact]
    public async Task Deploy_ProgramsCannotBeCheckedAfterClosing_FailsAndStillReportsWhatWasClosed()
    {
        await DeployFirstVersionAndFetchTheNextAsync();
        D.CloseProcesses = ["AppA.exe"];
        var processes = ClosingProcesses();
        processes
            .Setup(p => p.CloseAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessCloseResult(1, 0, [], [], "the list cannot be read"));

        var report = await RunAsync(DeploymentCodes.DeployOperation, processes.Object);

        report.Errors.Should().Equal(new OperationMessage(DeploymentCodes.UnexpectedError, "the list cannot be read"));
        CloseStep(report).Should().BeEquivalentTo(new { Result = StepResult.Failed, Arguments = new[] { "AppA.exe", "1", "0" } });
        AssertFirstVersionUntouched();
    }

    [Fact]
    public async Task Rollback_ProgramOfTheInstallationIsRunning_ClosesItAndRestoresTheFiles()
    {
        await DeployFirstVersionAndFetchTheNextAsync();
        var program = await StartProgramAsync("close");

        var report = await CreateService().RollbackAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        program.HasExited.Should().BeTrue();
        report.Steps.Select(s => s.Code).Should().ContainInOrder(DeploymentCodes.StepCloseProcesses, DeploymentCodes.StepStopService);
        File.ReadAllText(Path.Combine(_install, "app.dll")).Should().Be("v0");
    }

    // ---- S17 copy failure and automatic rollback ----------------------------------------------------

    [Fact]
    public async Task S17_Deploy_FileLockedDuringCopy_RollsBackAndStartsServices()
    {
        WriteInstall("a.txt", "a0");
        WriteInstall("z.txt", "z0");
        await PublishAndFetchAsync(("a.txt", "a1"), ("n.txt", "new"), ("z.txt", "z1"));
        // Readable (the backup can copy it) but not writable (the copy fails after a.txt and n.txt).
        using var locked = new FileStream(Path.Combine(_install, "z.txt"), FileMode.Open, FileAccess.Read, FileShare.Read);

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.RolledBack, Describe(report));
        report.Errors.Should().Contain(e => e.Code == DeploymentCodes.CopyFailed && e.Arguments[0] == "z.txt");
        locked.Dispose();
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["a.txt"] = "a0", ["z.txt"] = "z0" });
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B", "start:Svc B", "start:Svc A");
        var state = await DeploymentStateAsync();
        state.Backups.Should().BeEmpty("the backup was used up by the rollback");
        state.DeployedIdentity.Should().BeNull();
        BackupDirectories().Should().BeEmpty();
    }

    [Fact]
    public async Task Deploy_StateNotSavedAfterTheCopy_RollsBackAndStartsServices()
    {
        WriteInstall("app.dll", "v0");
        await PublishAndFetchAsync(("app.dll", "v1"), ("new.dll", "new"));
        var state = new FailingStateStore(_state);
        var progress = new SyncProgress(p =>
        {
            // The state file is held by another process just when the copied files are recorded.
            if (p.Code == DeploymentCodes.StepSaveInstalled)
                state.FailNextUpdate = true;
        });

        var report = await CreateService(state: state).DeployAsync("App B", progress: progress);

        report.Status.Should().Be(OperationStatus.RolledBack, Describe(report));
        report.Errors.Should().Contain(e => e.Code == OperationCodes.StateNotSaved);
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["app.dll"] = "v0" });
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B", "start:Svc B", "start:Svc A");
        var saved = await DeploymentStateAsync();
        saved.DeployedIdentity.Should().BeNull();
        saved.InstalledSucceeded.Should().BeFalse();
        saved.Backups.Should().BeEmpty("the backup was used up by the rollback");
        BackupDirectories().Should().BeEmpty();
    }

    [Fact]
    public async Task Deploy_StateNotSavedAfterTheCopyNorAfterTheRollback_LeavesThePendingBackupForARestore()
    {
        WriteInstall("app.dll", "v0");
        await PublishAndFetchAsync(("app.dll", "v1"));
        var state = new FailingStateStore(_state);
        var progress = new SyncProgress(p =>
        {
            if (p.Code is DeploymentCodes.StepSaveInstalled or DeploymentCodes.StepSaveRestored)
                state.FailNextUpdate = true;
        });

        var report = await CreateService(state: state).DeployAsync("App B", progress: progress);

        report.Status.Should().Be(OperationStatus.RolledBack, Describe(report));
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["app.dll"] = "v0" });
        var saved = await DeploymentStateAsync();
        saved.DeployedIdentity.Should().BeNull();
        saved.Backups.Should().ContainSingle().Which.Status.Should().Be(BackupStatus.Pending);
        (await CreateService().DeployAsync("App B")).Errors.Should().Contain(e => e.Code == DeploymentCodes.UnfinishedDeployment);
        (await CreateService().RollbackAsync("App B")).Status.Should().Be(OperationStatus.Success);
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["app.dll"] = "v0" });
    }

    [Fact]
    public async Task Deploy_PostDeployOutputLineLongerThanTheDiffLineLimit_IsCutInTheReport()
    {
        await PublishAndFetchAsync(("app.dll", "v1"));
        var longLine = new string('a', 600);
        D.PostDeploy = new PostDeployCommand { Command = HelperProcess.ExecutablePath, Args = $"exit x 0 {longLine} short" };

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success);
        report.CommandOutput.Should().Equal(new string('a', 500) + LineDiff.CutMarker, "short");
    }

    // ---- S18 post-deploy command fails ----------------------------------------------------------------

    [Fact]
    public async Task S18_Deploy_PostDeployCommandFails_FailsWithServicesStoppedOutputInReportAndVersionNotDeployed()
    {
        var version = await PublishAndFetchAsync(("app.dll", "v1"));
        D.PostDeploy = new PostDeployCommand { Command = HelperProcess.ExecutablePath, Args = "exit x 3 first-line last-line" };

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.PostDeployFailed, "3"));
        report.CommandOutput.Should().Equal("first-line", "last-line");
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B");
        Install()["app.dll"].Should().Be("v1");
        var state = await DeploymentStateAsync();
        state.DeployedIdentity.Should().BeNull();
        state.InstalledVersion.Should().Be(version);
        state.InstalledSucceeded.Should().BeFalse();
        state.Backups.Should().ContainSingle().Which.Status.Should().Be(BackupStatus.Complete, "the backup can restore the installation");
    }

    [Fact]
    public async Task S18_Deploy_PostDeployCommandTimesOut_KillsItAndFailsWithServicesStopped()
    {
        await PublishAndFetchAsync(("app.dll", "v1"));
        D.PostDeploy = new PostDeployCommand { Command = HelperProcess.ExecutablePath, Args = "wait x", TimeoutSeconds = 1 };

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.PostDeployTimeout, "1"));
        report.CommandOutput.Should().Contain("READY");
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B");
        (await DeploymentStateAsync()).DeployedIdentity.Should().BeNull();
    }

    [Fact]
    public async Task Deploy_PostDeployTimeout_KillsTheWholeProcessTree()
    {
        await PublishAndFetchAsync(("app.dll", "v1"));
        D.PostDeploy = new PostDeployCommand { Command = HelperProcess.ExecutablePath, Args = "spawn-child x", TimeoutSeconds = 2 };

        var report = await CreateService().DeployAsync("App B");

        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.PostDeployTimeout, "2"));
        var childLine = report.CommandOutput.Should().Contain(l => l.StartsWith("CHILD ")).Which;
        var childId = int.Parse(childLine["CHILD ".Length..], System.Globalization.CultureInfo.InvariantCulture);
        IsRunning(childId).Should().BeFalse("the child of the command is killed with it");
    }

    [Fact]
    public async Task Deploy_PostDeployCommandReadingStdin_DoesNotHang()
    {
        await PublishAndFetchAsync(("app.dll", "v1"));
        D.PostDeploy = new PostDeployCommand { Command = HelperProcess.ExecutablePath, Args = "read-stdin x", TimeoutSeconds = 30 };

        var report = await CreateService().DeployAsync("App B").WaitAsync(TimeSpan.FromSeconds(25));

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        report.CommandOutput.Should().Equal("READ 0");
    }

    [Fact]
    public async Task Deploy_AfterFailedPostDeploy_IsNotSkippedWithoutForce()
    {
        await PublishAndFetchAsync(("app.dll", "v1"));
        D.PostDeploy = new PostDeployCommand { Command = HelperProcess.ExecutablePath, Args = "exit x 1" };
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Failed);
        D.PostDeploy = new PostDeployCommand { Command = HelperProcess.ExecutablePath, Args = "exit x 0" };
        _services.ClearCalls();

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B", "start:Svc B", "start:Svc A");
    }

    [Fact]
    public async Task Deploy_SourceBackToTheDeployedPackageAfterAFailedCommand_DeploysItAgainInsteadOfNoChange()
    {
        var v1 = await PublishAndFetchAsync(("app.dll", "v1"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        var v2 = await PublishAndFetchAsync(("app.dll", "v2"));
        D.PostDeploy = new PostDeployCommand { Command = HelperProcess.ExecutablePath, Args = "exit x 1" };
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Failed);
        D.PostDeploy = null;
        // The broken build is withdrawn from the share: the source fetches the deployed package again.
        Directory.Delete(Path.Combine(_share, v2), true);
        (await FetchAsync()).Report.Status.Should().Be(OperationStatus.Success);
        var before = await CreateService().GetInfoAsync("App B");
        before!.FetchedVersion.Should().Be(v1);
        before.NewerFetched.Should().BeTrue("the installation holds the files of the failed run, not the fetched package");
        _services.ClearCalls();

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        Install()["app.dll"].Should().Be("v1");
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B", "start:Svc B", "start:Svc A");
        _services["Svc A"].Status.Should().Be(ServiceStatus.Running);
        var state = await DeploymentStateAsync();
        state.DeployedVersion.Should().Be(v1);
        state.InstalledVersion.Should().Be(v1);
        state.InstalledSucceeded.Should().BeTrue();
        (await CreateService().GetInfoAsync("App B"))!.NewerFetched.Should().BeFalse();
    }

    // ---- S19 compared files -------------------------------------------------------------------------

    [Fact]
    public async Task S19_Deploy_ComparedFileDiffers_IsNotOverwrittenAndTheDifferenceIsReported()
    {
        D.CompareFiles = ["app.config"];
        WriteInstall("app.config", "line1\nold\nline3\n");
        await PublishAndFetchAsync(("app.dll", "v1"), ("app.config", "line1\nnew\nline3\n"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        Install()["app.config"].Should().Be("line1\nold\nline3\n");
        var difference = report.FileDifferences.Should().ContainSingle().Subject;
        difference.RelativePath.Should().Be("app.config");
        difference.InstalledPath.Should().Be(Path.Combine(_install, "app.config"));
        difference.PackagePath.Should().Be(Path.Combine(_root, "AppB", "app.config"));
        difference.DiffLines.Should().Contain("-old").And.Contain("+new");
        (await DeploymentStateAsync()).Manifest.Should().Equal("app.dll");
    }

    [Fact]
    public async Task S19_Deploy_ComparedFileMissingInInstallation_IsCopiedOutsideTheManifest()
    {
        D.CompareFiles = ["app.config"];
        await PublishAndFetchAsync(("app.dll", "v1"), ("app.config", "config v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        report.FileDifferences.Should().BeEmpty();
        Install()["app.config"].Should().Be("config v1");
        (await DeploymentStateAsync()).Manifest.Should().Equal("app.dll");
    }

    [Fact]
    public async Task Deploy_ComparedFileIdentical_IsNotReported()
    {
        D.CompareFiles = ["*.config"];
        WriteInstall(@"cfg\app.config", "same");
        await PublishAndFetchAsync(("app.dll", "v1"), (@"cfg\app.config", "same"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        report.FileDifferences.Should().BeEmpty();
    }

    [Fact]
    public async Task Deploy_ComparedFileWithAVeryLongLine_ReportsTheDifferenceWithShortenedLines()
    {
        D.CompareFiles = ["app.json"];
        WriteInstall("app.json", new string('a', 20_000));
        await PublishAndFetchAsync(("app.dll", "v1"), ("app.json", new string('b', 20_000)));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        var difference = report.FileDifferences.Should().ContainSingle().Subject;
        difference.DiffLines.Should().HaveCount(3);
        difference.DiffLines.Should().OnlyContain(l => l.Length <= 1_000);
        difference.Truncated.Should().BeTrue();
    }

    [Fact]
    public async Task Deploy_ComparedBinaryFileDiffers_IsReportedWithoutALineDiff()
    {
        D.CompareFiles = ["native.bin"];
        WriteInstall("native.bin", "MZ\0\0old " + new string('x', 5_000));
        await PublishAndFetchAsync(("app.dll", "v1"), ("native.bin", "MZ\0\0new " + new string('y', 5_000)));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        Install()["native.bin"].Should().StartWith("MZ\0\0old");
        var difference = report.FileDifferences.Should().ContainSingle().Subject;
        difference.RelativePath.Should().Be("native.bin");
        difference.DiffLines.Should().BeEmpty();
        difference.Binary.Should().BeTrue();
    }

    // ---- S20 same package ---------------------------------------------------------------------------

    [Fact]
    public async Task S20_Deploy_SamePackageAlreadyDeployed_ReturnsNoChangeWithoutTouchingServices()
    {
        await PublishAndFetchAsync(("app.dll", "v1"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        _services.ClearCalls();

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.NoChange, Describe(report));
        report.Steps.Should().Contain(s => s.Code == DeploymentCodes.StepAlreadyDeployed);
        _services.Calls.Should().BeEmpty();
        (await DeploymentStateAsync()).Backups.Should().HaveCount(1);
    }

    [Fact]
    public async Task S20_Deploy_SamePackageWithForce_DeploysAgain()
    {
        await PublishAndFetchAsync(("app.dll", "v1"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        _services.ClearCalls();

        var report = await CreateService().DeployAsync("App B", force: true);

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B", "start:Svc B", "start:Svc A");
        (await DeploymentStateAsync()).Backups.Should().HaveCount(2);
    }

    [Fact]
    public async Task Deploy_WholeFolderSource_IsNeverNoChange()
    {
        _sources[0].Pick = PackagePick.WholeFolder;
        WriteFile(Path.Combine(_share, "app.dll"), "v1");
        (await FetchAsync()).Report.Status.Should().Be(OperationStatus.Success);
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, "a source without identity is always treated as new");
    }

    // ---- S21 source not fetched ---------------------------------------------------------------------

    [Fact]
    public async Task S21_Deploy_SourceNotFetched_FailsAskingToFetchFirst()
    {
        Publish(("app.dll", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.SourceNotFetched, "App B"));
        _services.Calls.Should().BeEmpty();
    }

    // ---- S22 warnings after the files are in place --------------------------------------------------

    [Fact]
    public async Task S22_Deploy_ServiceDoesNotStart_EndsWithWarningNamingTheService()
    {
        _services["Svc A"].OnStart = () => new ServiceControlResult(ServiceControlOutcome.Timeout, "did not start");
        var version = await PublishAndFetchAsync(("app.dll", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Warning, Describe(report));
        report.Warnings.Should().Contain(w => w.Code == DeploymentCodes.ServiceNotStarted && w.Arguments[0] == "Svc A");
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B", "start:Svc B", "start:Svc A");
        (await DeploymentStateAsync()).DeployedVersion.Should().Be(version, "warnings do not undo the deployment");
    }

    [Fact]
    public async Task Deploy_UnexpectedErrorWhileStartingAService_StartsTheOthersAndEndsWithWarning()
    {
        _services["Svc B"].OnStart = () => throw new InvalidOperationException("unexpected service error");
        var version = await PublishAndFetchAsync(("app.dll", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Warning, Describe(report));
        report.Warnings.Should().Contain(new OperationMessage(DeploymentCodes.ServiceNotStarted, "Svc B", "unexpected service error"));
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B", "start:Svc B", "start:Svc A");
        _services["Svc A"].Status.Should().Be(ServiceStatus.Running);
        var state = await DeploymentStateAsync();
        state.DeployedVersion.Should().Be(version);
        state.InstalledSucceeded.Should().BeTrue();
    }

    [Fact]
    public async Task S22_Deploy_EndpointDoesNotRespond_EndsWithWarningNamingTheAddress()
    {
        _endpoints
            .Setup(e => e.CheckHealthWithResponseAsync(Url, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ServiceStatus.Unavailable, "503 starting"));
        D.VerifyEndpoints = [Url];
        D.VerifyTimeoutSeconds = 1;
        await PublishAndFetchAsync(("app.dll", "v1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Warning, Describe(report));
        report.Warnings.Should().Contain(new OperationMessage(DeploymentCodes.EndpointNotResponding, Url, "503 starting"));
        _endpoints.Verify(e => e.CheckHealthWithResponseAsync(Url, It.IsAny<CancellationToken>()), Times.AtLeast(2));
    }

    // ---- S23 cleanup by manifest --------------------------------------------------------------------

    [Fact]
    public async Task S23_Deploy_FileGoneFromPackage_IsMovedToTheBackup()
    {
        await PublishAndFetchAsync(("a.txt", "a1"), ("old.txt", "old1"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        await PublishAndFetchAsync(("a.txt", "a2"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["a.txt"] = "a2" });
        var latest = (await DeploymentStateAsync()).Backups[^1].Directory;
        Directory.GetFiles(BackupDirectories().Single(d => Path.GetFileName(d) == latest), "old.txt", SearchOption.AllDirectories)
            .Should().ContainSingle().Which.Should().Match(f => File.ReadAllText(f) == "old1");
    }

    [Fact]
    public async Task S23_Deploy_LocalFileOutsideTheManifest_IsUntouched()
    {
        WriteInstall("local.txt", "mine");
        WriteInstall(@"logs\today.log", "log");
        await PublishAndFetchAsync(("a.txt", "a1"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        await PublishAndFetchAsync(("a.txt", "a2"));

        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);

        Install().Should().BeEquivalentTo(new Dictionary<string, string>
        {
            ["a.txt"] = "a2", ["local.txt"] = "mine", [@"logs\today.log"] = "log"
        });
    }

    // ---- S24 retention and broken state -------------------------------------------------------------

    [Fact]
    public async Task S24_Deploy_MoreBackupsThanKeepBackups_RemovesTheOldest()
    {
        D.KeepBackups = 2;
        var service = CreateService();
        var created = new List<string>();
        for (var i = 1; i <= 4; i++)
        {
            await PublishAndFetchAsync(("app.dll", $"v{i}"));
            (await service.DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
            created.Add((await DeploymentStateAsync()).Backups[^1].Directory);
        }

        var state = await DeploymentStateAsync();
        state.Backups.Select(b => b.Directory).Should().Equal(created[2], created[3]);
        BackupDirectories().Select(Path.GetFileName).Should().BeEquivalentTo(created[2], created[3]);
    }

    [Fact]
    public async Task S24_Deploy_CorruptedState_IsNotSkippedAndWarns()
    {
        await PublishAndFetchAsync(("app.dll", "v1"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        _app.Write("deploy-state.json", "{ broken");

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        report.Warnings.Should().Contain(w => w.Code == OperationCodes.StateCorrupted);
    }

    [Fact]
    public async Task S24_Deploy_CorruptedState_DoesNotCleanUpByManifest()
    {
        await PublishAndFetchAsync(("a.txt", "a1"), ("gone.txt", "g1"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        await PublishAndFetchAsync(("a.txt", "a2"));
        _app.Write("deploy-state.json", "{ broken");

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["a.txt"] = "a2", ["gone.txt"] = "g1" });
    }

    [Fact]
    public async Task Deploy_PendingBackupOlderThanTheLatest_IsKeptByRetention()
    {
        D.KeepBackups = 1;
        await PublishAndFetchAsync(("app.dll", "v1"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        await PublishAndFetchAsync(("app.dll", "v2"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        // A backup left pending by a failed rollback, older than the latest one (prepared by hand).
        const string first = "20200101-000000000";
        Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(BackupDirectories()[0])!, first));
        await _state.UpdateAsync(state =>
        {
            state.Deployments["App B"].Backups.Insert(0, new BackupRecord { Directory = first, Status = BackupStatus.Pending });
            return state;
        });
        await PublishAndFetchAsync(("app.dll", "v3"));

        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);

        var backups = (await DeploymentStateAsync()).Backups;
        backups.Should().HaveCount(2);
        backups[0].Status.Should().Be(BackupStatus.Pending);
        backups[0].Directory.Should().Be(first);
        backups[1].Status.Should().Be(BackupStatus.Complete);
        BackupDirectories().Select(Path.GetFileName).Should().Contain(first);
    }

    // ---- S25 rollback -------------------------------------------------------------------------------

    [Fact]
    public async Task S25_Rollback_AfterDeploy_RestoresInstallationStateAndServices()
    {
        WriteInstall("keep.txt", "local");
        var v1 = await PublishAndFetchAsync(("a.txt", "a1"), ("gone.txt", "g1"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        var v1Backup = (await DeploymentStateAsync()).Backups.Single().Directory;
        await PublishAndFetchAsync(("a.txt", "a2"), ("new.txt", "n2"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["keep.txt"] = "local", ["a.txt"] = "a2", ["new.txt"] = "n2" });
        _services.ClearCalls();

        var report = await CreateService().RollbackAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        report.Operation.Should().Be(DeploymentCodes.RollbackOperation);
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["keep.txt"] = "local", ["a.txt"] = "a1", ["gone.txt"] = "g1" });
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B", "start:Svc B", "start:Svc A");
        var state = await DeploymentStateAsync();
        state.InstalledVersion.Should().Be(v1);
        state.DeployedVersion.Should().Be(v1);
        state.InstalledSucceeded.Should().BeTrue();
        state.Manifest.Should().BeEquivalentTo("a.txt", "gone.txt");
        state.Backups.Select(b => b.Directory).Should().Equal(v1Backup);
        BackupDirectories().Select(Path.GetFileName).Should().Equal(v1Backup);
        LoggedOperations().Should().EndWith(DeploymentCodes.RollbackOperation);
    }

    [Fact]
    public async Task S25_Rollback_WithoutBackup_FailsWithoutChanges()
    {
        WriteInstall("app.dll", "v0");

        var report = await CreateService().RollbackAsync("App B");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.NoBackup, "App B"));
        AssertNothingChanged(("app.dll", "v0"));
    }

    [Fact]
    public async Task Rollback_BackupDirectoryInStatePointsOutsideTheBackups_FailsWithoutChanges()
    {
        WriteInstall("x.txt", "v0");
        await PublishAndFetchAsync(("x.txt", "v1"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        var real = BackupDirectories().Single();
        var outside = Path.Combine(_app.Path, "outside");
        Directory.CreateDirectory(Path.Combine(outside, "files"));
        File.Copy(Path.Combine(real, "backup.json"), Path.Combine(outside, "backup.json"));
        File.WriteAllText(Path.Combine(outside, "files", "x.txt"), "outside");
        var relative = Path.GetRelativePath(Path.GetDirectoryName(real)!, outside);
        relative.Should().StartWith("..");
        var edited = await _state.UpdateAsync(s =>
        {
            s.Deployments[D.Name].Backups[^1].Directory = relative;
            return s;
        });
        edited.Saved.Should().BeTrue();
        _services.ClearCalls();

        var report = await CreateService().RollbackAsync("App B");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(e => e.Code == DeploymentCodes.BackupUnreadable);
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["x.txt"] = "v1" });
        _services.Calls.Should().BeEmpty();
        Directory.Exists(real).Should().BeTrue();
        File.ReadAllText(Path.Combine(outside, "files", "x.txt")).Should().Be("outside");
    }

    [Fact]
    public async Task Rollback_ToAVersionWhoseRunFailed_LeavesNoDeployedVersionAndChecksTheEndpoints()
    {
        await PublishAndFetchAsync(("app.dll", "v1"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        var v2 = await PublishAndFetchAsync(("app.dll", "v2"));
        D.PostDeploy = new PostDeployCommand { Command = HelperProcess.ExecutablePath, Args = "exit x 1" };
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Failed);
        D.PostDeploy = null;
        await PublishAndFetchAsync(("app.dll", "v3"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        D.VerifyEndpoints = [Url];
        _endpoints.Invocations.Clear();

        var report = await CreateService().RollbackAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        Install()["app.dll"].Should().Be("v2");
        var state = await DeploymentStateAsync();
        state.InstalledVersion.Should().Be(v2);
        state.InstalledSucceeded.Should().BeFalse();
        state.DeployedIdentity.Should().BeNull("the restored version never deployed successfully");
        state.DeployedVersion.Should().BeNull();
        state.DeployedAt.Should().BeNull();
        _endpoints.Verify(e => e.CheckHealthWithResponseAsync(Url, It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    // ---- S26 update ---------------------------------------------------------------------------------

    [Fact]
    public async Task S26_Update_NewPackageOnTheShare_FetchesAndDeploysInOneAction()
    {
        var version = Publish(("app.dll", "v1"));

        var report = await CreateService().UpdateAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        report.Operation.Should().Be(DeploymentCodes.UpdateOperation);
        report.Steps.Select(s => s.Code).Should().Contain(PackageFetchCodes.StepPick).And.Contain(DeploymentCodes.StepCopyFiles);
        Install()["app.dll"].Should().Be("v1");
        (await DeploymentStateAsync()).DeployedVersion.Should().Be(version);
        LoggedOperations(includeFetch: true).Should().Equal(DeploymentCodes.UpdateOperation);
    }

    [Fact]
    public async Task S26_Update_NothingNew_ReturnsNoChangeWithoutTouchingServices()
    {
        Publish(("app.dll", "v1"));
        (await CreateService().UpdateAsync("App B")).Status.Should().Be(OperationStatus.Success);
        _services.ClearCalls();

        var report = await CreateService().UpdateAsync("App B");

        report.Status.Should().Be(OperationStatus.NoChange, Describe(report));
        _services.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Update_SourceUnavailable_FailsWithoutDeploying()
    {
        Directory.Delete(_share);

        var report = await CreateService().UpdateAsync("App B");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(e => e.Code == PackageFetchCodes.SourceUnavailable);
        _services.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Update_NewPackage_HoldsItsOwnLocksWithoutBeingBusyWhileASecondProcessFetchIsRefused()
    {
        Publish(("a.txt", "a1"), ("b.txt", "b1"));
        using var paused = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        var progress = new SyncProgress(p =>
        {
            if (p.Code == DeploymentCodes.StepCopyFiles && !paused.IsSet)
            {
                paused.Set();
                resume.Wait(TimeSpan.FromSeconds(60));
            }
        });

        var update = CreateService().UpdateAsync("App B", progress: progress);
        paused.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue("the update reaches the copy");
        using (var other = HelperProcess.Start("lock", _app.Path, "source", "App B"))
            (await other.ReadLineAsync()).Should().Be($"BUSY {OperationCodes.OperationInProgress}");
        resume.Set();
        var report = await update;

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        report.Errors.Should().NotContain(e => e.Code == OperationCodes.OperationInProgress);
    }

    // ---- locks and names ----------------------------------------------------------------------------

    [Fact]
    public async Task Deploy_SameDeploymentInParallel_SecondReportsOperationInProgress()
    {
        await PublishAndFetchAsync(("a.txt", "a1"));
        using var paused = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        var progress = new SyncProgress(p =>
        {
            if (p.Code == DeploymentCodes.StepCopyFiles && !paused.IsSet)
            {
                paused.Set();
                resume.Wait(TimeSpan.FromSeconds(60));
            }
        });

        var first = CreateService().DeployAsync("App B", progress: progress);
        paused.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue();
        var second = await CreateService().DeployAsync("app b");
        resume.Set();

        second.Status.Should().Be(OperationStatus.Failed);
        second.Errors.Should().Contain(e => e.Code == OperationCodes.OperationInProgress);
        (await first).Status.Should().Be(OperationStatus.Success);
    }

    [Fact]
    public async Task Deploy_DeploymentNamedDotDot_CreatesAndRemovesNothingOutsideBackups()
    {
        D.Name = "..";
        D.KeepBackups = 1;
        WriteFile(Path.Combine(_root, "other", "keep.txt"), "keep");
        await PublishAndFetchAsync(("app.dll", "v1"));
        var before = Snapshot(_app.Path, except: Path.Combine(_root, "_backups"));

        for (var i = 0; i < 3; i++)
            (await CreateService().DeployAsync("..", force: true)).Status.Should().Be(OperationStatus.Success);

        var after = Snapshot(_app.Path, except: Path.Combine(_root, "_backups"));
        after.Where(e => !e.StartsWith(_install, StringComparison.OrdinalIgnoreCase) && !IsBookkeeping(e))
            .Should().BeEquivalentTo(before.Where(e => !e.StartsWith(_install, StringComparison.OrdinalIgnoreCase) && !IsBookkeeping(e)));
        var segments = Directory.GetDirectories(Path.Combine(_root, "_backups"));
        segments.Should().ContainSingle().Which.Should().NotEndWith("..");
        Directory.GetDirectories(segments[0]).Should().ContainSingle("retention kept one backup");
    }

    // ---- S35 exclusions -----------------------------------------------------------------------------

    [Fact]
    public async Task S35_Deploy_ManifestFileLaterExcludedOrCompared_IsUntouched()
    {
        await PublishAndFetchAsync(("a.txt", "a1"), ("db.properties", "pkg1"), ("app.config", "pkg1"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        WriteInstall("db.properties", "local");
        WriteInstall("app.config", "local");
        D.ExcludeFiles = ["DB.PROPERTIES"];
        D.CompareFiles = ["app.config"];
        await PublishAndFetchAsync(("a.txt", "a2"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        Install().Should().BeEquivalentTo(new Dictionary<string, string>
        {
            ["a.txt"] = "a2", ["db.properties"] = "local", ["app.config"] = "local"
        });
    }

    [Fact]
    public async Task S35_Deploy_ExcludedFileStillInThePackage_IsNotOverwritten()
    {
        WriteInstall("db.properties", "local");
        D.ExcludeFiles = ["*.properties"];
        await PublishAndFetchAsync(("a.txt", "a1"), ("db.properties", "pkg1"), (@"sub\x.properties", "pkg1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["a.txt"] = "a1", ["db.properties"] = "local" });
    }

    [Fact]
    public async Task S35_Deploy_NoFilesLeftAfterExclusions_FailsBeforeStoppingServices()
    {
        D.ExcludeDirs = ["*"];
        await PublishAndFetchAsync((@"AppB\app.dll", "v1"), (@"AppB\cfg\app.config", "c1"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Failed);
        report.Errors.Should().Contain(e => e.Code == DeploymentCodes.NoFilesToDeploy);
        _services.Calls.Should().BeEmpty();
        Install().Should().BeEmpty();
    }

    [Fact]
    public async Task Deploy_ExcludeDirsStar_CopiesOnlyTheFilesOfThePackageRoot()
    {
        D.ExcludeDirs = ["*"];
        WriteInstall(@"config\local.xml", "local");
        await PublishAndFetchAsync(("app.dll", "v1"), (@"config\local.xml", "pkg"), (@"bin\lib.dll", "lib"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["app.dll"] = "v1", [@"config\local.xml"] = "local" });
    }

    [Fact]
    public async Task Deploy_ExcludeDirsPattern_SkipsMatchingSubdirectoriesOnly()
    {
        D.ExcludeDirs = ["Config", @"plugins\old*"];
        await PublishAndFetchAsync(("app.dll", "v1"), (@"config\a.xml", "x"), (@"plugins\old1\p.dll", "x"), (@"plugins\new\p.dll", "p"));

        var report = await CreateService().DeployAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["app.dll"] = "v1", [@"plugins\new\p.dll"] = "p" });
    }

    // ---- S36 backup and rollback failures -----------------------------------------------------------

    [Fact]
    public async Task S36_Deploy_BackupFails_FailsWithInstallationUntouchedAndServicesStarted()
    {
        WriteInstall("a.txt", "a0");
        await PublishAndFetchAsync(("a.txt", "a1"), ("b.txt", "b1"));
        using (new FileStream(Path.Combine(_install, "a.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var report = await CreateService().DeployAsync("App B");

            report.Status.Should().Be(OperationStatus.Failed);
            report.Errors.Should().Contain(e => e.Code == DeploymentCodes.BackupFailed);
        }

        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["a.txt"] = "a0" });
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B", "start:Svc B", "start:Svc A");
        (await DeploymentStateAsync()).Backups.Should().BeEmpty();
        BackupDirectories().Should().BeEmpty("the partial backup is removed");
    }

    [Fact]
    public async Task S36_Deploy_RollbackFails_FailsWithTheListKeepsServicesStoppedAndRefusesTheNextDeployUntilRestored()
    {
        WriteInstall("a.txt", "a0");
        WriteInstall("z.txt", "z0");
        await PublishAndFetchAsync(("a.txt", "a1"), ("n.txt", "new"), ("z.txt", "z1"));
        var lockedZ = new FileStream(Path.Combine(_install, "z.txt"), FileMode.Open, FileAccess.Read, FileShare.Read);
        FileStream? lockedA = null;
        var progress = new SyncProgress(p =>
        {
            // After a.txt is overwritten, hold it so that the automatic rollback cannot write it back.
            if (p.Code == DeploymentCodes.ProgressFile && p.Arguments[0] == "a.txt" && lockedA is null)
                lockedA = new FileStream(Path.Combine(_install, "a.txt"), FileMode.Open, FileAccess.Read, FileShare.None);
        });

        var report = await CreateService().DeployAsync("App B", progress: progress);

        lockedZ.Dispose();
        lockedA?.Dispose();
        report.Status.Should().Be(OperationStatus.Failed, Describe(report));
        report.Errors.Should().Contain(new OperationMessage(DeploymentCodes.RollbackFailed, "a.txt"));
        _services.Calls.Should().Equal("stop:Svc A", "stop:Svc B");
        (await DeploymentStateAsync()).Backups.Should().ContainSingle().Which.Status.Should().Be(BackupStatus.Pending);

        var refused = await CreateService().DeployAsync("App B", force: true);
        refused.Status.Should().Be(OperationStatus.Failed);
        refused.Errors.Should().Contain(new OperationMessage(DeploymentCodes.UnfinishedDeployment, "App B"));

        var restored = await CreateService().RollbackAsync("App B");
        restored.Status.Should().Be(OperationStatus.Success, Describe(restored));
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["a.txt"] = "a0", ["z.txt"] = "z0" });
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
    }

    // ---- S37 process killed in the middle of the copy -----------------------------------------------

    [Fact]
    public async Task S37_Deploy_ProcessKilledDuringCopy_NextDeployRefusesAndRollbackRestoresTheStateBefore()
    {
        WriteInstall("keep.txt", "local");
        var v1Files = Enumerable.Range(1, 5).Select(i => ($"f{i}.txt", $"v1-{i}")).ToArray();
        var v1 = await PublishAndFetchAsync(v1Files);
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        var expected = Install();
        await PublishAndFetchAsync(Enumerable.Range(1, 6).Select(i => ($"f{i}.txt", $"v2-{i}")).ToArray());

        var configPath = Path.Combine(_app.Path, "helper-config.json");
        await File.WriteAllTextAsync(configPath, JsonSerializer.Serialize(new HelperDeployConfiguration
        {
            PackagesRoot = _root, Sources = _sources, Deployments = _deployments
        }));
        using (var crashing = HelperProcess.Start("deploy-freeze", _app.Path, configPath, "App B", "2"))
        {
            (await crashing.ReadLineAsync()).Should().Be("FROZEN");
            await crashing.KillAsync();
        }

        Install()["f1.txt"].Should().Be("v2-1", "the helper copied two files before it died");
        Install()["f3.txt"].Should().Be("v1-3");
        _services.ClearCalls();

        var refused = await CreateService().DeployAsync("App B");
        refused.Status.Should().Be(OperationStatus.Failed);
        refused.Errors.Should().Contain(new OperationMessage(DeploymentCodes.UnfinishedDeployment, "App B"));
        _services.Calls.Should().BeEmpty();

        var restored = await CreateService().RollbackAsync("App B");

        restored.Status.Should().Be(OperationStatus.Success, Describe(restored));
        Install().Should().BeEquivalentTo(expected);
        var state = await DeploymentStateAsync();
        state.DeployedVersion.Should().Be(v1);
        state.InstalledVersion.Should().Be(v1);
        state.Backups.Should().ContainSingle().Which.Status.Should().Be(BackupStatus.Complete);
    }

    // ---- S38 / S39 rollback after retries and compared files ----------------------------------------

    [Fact]
    public async Task S38_Deploy_RetryAfterFailedCommandSucceeds_RollbackReturnsToTheVersionBeforeTheFirstAttempt()
    {
        var v1 = await PublishAndFetchAsync(("app.dll", "v1"), ("v1only.txt", "x"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        await PublishAndFetchAsync(("app.dll", "v2"));
        D.PostDeploy = new PostDeployCommand { Command = HelperProcess.ExecutablePath, Args = "exit x 1" };
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Failed);
        D.PostDeploy = new PostDeployCommand { Command = HelperProcess.ExecutablePath, Args = "exit x 0" };

        var retry = await CreateService().DeployAsync("App B");

        retry.Status.Should().Be(OperationStatus.Success, Describe(retry));
        retry.Steps.Should().Contain(s => s.Code == DeploymentCodes.StepReuseBackup);
        (await DeploymentStateAsync()).Backups.Should().HaveCount(2, "the retry reuses the backup of the failed attempt");

        var restored = await CreateService().RollbackAsync("App B");

        restored.Status.Should().Be(OperationStatus.Success, Describe(restored));
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["app.dll"] = "v1", ["v1only.txt"] = "x" });
        var state = await DeploymentStateAsync();
        state.DeployedVersion.Should().Be(v1);
        state.InstalledVersion.Should().Be(v1);
    }

    [Fact]
    public async Task S39_Rollback_AfterDeployCopiedAMissingComparedFile_RemovesIt()
    {
        D.CompareFiles = ["app.config"];
        WriteInstall("app.dll", "v0");
        await PublishAndFetchAsync(("app.dll", "v1"), ("app.config", "config"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        Install().Should().ContainKey("app.config");

        var report = await CreateService().RollbackAsync("App B");

        report.Status.Should().Be(OperationStatus.Success, Describe(report));
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["app.dll"] = "v0" });
        var state = await DeploymentStateAsync();
        state.InstalledIdentity.Should().BeNull();
        state.DeployedIdentity.Should().BeNull();
        state.Manifest.Should().BeEmpty();
        state.Backups.Should().BeEmpty();
    }

    // ---- read model and registration ----------------------------------------------------------------

    [Fact]
    public async Task GetInfo_AfterDeployAndNewerFetch_ReportsBothVersionsAndTheNewerFlag()
    {
        var v1 = await PublishAndFetchAsync(("app.dll", "v1"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        (await CreateService().GetInfoAsync("App B"))!.NewerFetched.Should().BeFalse();
        var v2 = await PublishAndFetchAsync(("app.dll", "v2"));

        var info = await CreateService().GetInfoAsync("app b");

        info.Should().NotBeNull();
        info!.Name.Should().Be("App B");
        info.From.Should().Be("App B");
        info.DeployedVersion.Should().Be(v1);
        info.InstalledVersion.Should().Be(v1);
        info.FetchedVersion.Should().Be(v2);
        info.NewerFetched.Should().BeTrue();
        info.PendingBackup.Should().BeFalse();
        info.BackupCount.Should().Be(1);
        (await CreateService().GetInfoAsync("Nope")).Should().BeNull();
    }

    [Fact]
    public void AddInfrastructure_RegistersDeploymentServiceAndProcessRunnerAsSingletons()
    {
        using var provider = new ServiceCollection().AddInfrastructure().BuildServiceProvider();

        provider.GetRequiredService<IDeploymentService>().Should().BeOfType<DeploymentService>()
            .And.BeSameAs(provider.GetRequiredService<IDeploymentService>());
        provider.GetRequiredService<IProcessRunner>().Should().BeOfType<ProcessRunner>();
    }

    // ---- helpers ------------------------------------------------------------------------------------

    private sealed record RunningProgram(string Name, HelperProcess Process)
    {
        public bool HasExited => Process.HasExited;
    }

    /// <summary>Starts a program with a window from the folder <c>bin</c> of an installation and lists it in <c>closeProcesses</c>.</summary>
    private async Task<RunningProgram> StartProgramAsync(string onClose, string? installation = null)
    {
        var name = $"sc-close-{Guid.NewGuid():N}"[..20];
        var process = HelperProcess.StartIn(Path.Combine(installation ?? _install, "bin"), name, "window", _app.Path, onClose);
        _cleanup.Add(process);
        (await process.ReadLineAsync()).Should().Be("READY");
        D.CloseProcesses = [name + ".exe"];
        return new RunningProgram(name, process);
    }

    private static OperationStep CloseStep(OperationReport report) =>
        report.Steps.Should().ContainSingle(s => s.Code == DeploymentCodes.StepCloseProcesses).Which;

    /// <summary>Processes that may be closed; the test decides how closing them ends.</summary>
    private static Mock<IProcessRunner> ClosingProcesses()
    {
        var processes = new Mock<IProcessRunner>(MockBehavior.Strict);
        processes.Setup(p => p.FindUnclosable(It.IsAny<IReadOnlyList<string>>(), It.IsAny<string>())).Returns([]);
        return processes;
    }

    /// <summary>v0 replaced by v1 (so there is a backup to restore), v2 fetched; the service calls so far are forgotten.</summary>
    private async Task DeployFirstVersionAndFetchTheNextAsync()
    {
        WriteInstall("app.dll", "v0");
        await PublishAndFetchAsync(("app.dll", "v1"));
        (await CreateService().DeployAsync("App B")).Status.Should().Be(OperationStatus.Success);
        await PublishAndFetchAsync(("app.dll", "v2"));
        _services.ClearCalls();
    }

    private void AssertFirstVersionUntouched()
    {
        Install().Should().BeEquivalentTo(new Dictionary<string, string> { ["app.dll"] = "v1" });
        _services.Calls.Should().BeEmpty();
        BackupDirectories().Should().ContainSingle("the one of the first deployment");
    }

    private Task<OperationReport> RunAsync(string operation, IProcessRunner processes) =>
        operation == DeploymentCodes.RollbackOperation
            ? CreateService(processes).RollbackAsync("App B")
            : CreateService(processes).DeployAsync("App B");

    private DeploymentService CreateService(IProcessRunner? processes = null, IDeployStateStore? state = null)
    {
        var configuration = new Mock<IMergedConfigurationService>();
        configuration
            .Setup(c => c.GetAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MergedConfiguration
            {
                PackageSources = _sources.Select(s => new ConfigItem<PackageSource>(s, ItemOrigin.Local)).ToList(),
                Deployments = _deployments.Select(d => new ConfigItem<Deployment>(d, ItemOrigin.Local)).ToList(),
                PackagesRoot = _root
            });
        var log = new FileOperationLog(_app.FileSystem, _time);
        var fetch = new PackageFetchService(configuration.Object, _lock, _state, log, _app.FileSystem, _time);
        return new DeploymentService(
            configuration.Object, _lock, state ?? _state, log, fetch, _services, processes ?? new ProcessRunner(), _endpoints.Object, _time,
            new DeploymentOptions { CloseTimeout = TimeSpan.FromSeconds(5), KillGracePeriod = TimeSpan.FromSeconds(5), VerifyRetryInterval = TimeSpan.FromMilliseconds(100) });
    }

    /// <summary>What the "Deploy" confirmation of the UI passes as the confirmed package, read from the state now.</summary>
    private async Task<string> ConfirmedPackageAsync() =>
        (await CreateService().GetInfoAsync("App B"))!.FetchId ?? string.Empty;

    private Task<PackageFetchResult> FetchAsync(bool force = false, IDeployStateStore? state = null)
    {
        var configuration = new Mock<IMergedConfigurationService>();
        configuration
            .Setup(c => c.GetAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MergedConfiguration
            {
                PackageSources = _sources.Select(s => new ConfigItem<PackageSource>(s, ItemOrigin.Local)).ToList(),
                PackagesRoot = _root
            });
        return new PackageFetchService(configuration.Object, _lock, state ?? _state, new FileOperationLog(_app.FileSystem, _time), _app.FileSystem, _time)
            .FetchAsync("App B", force);
    }

    /// <summary>Publishes a new build folder on the share (newer than every earlier one); returns its version.</summary>
    private string Publish(params (string Path, string Content)[] files)
    {
        _builds++;
        var name = $"build-{_builds}";
        var folder = Path.Combine(_share, name);
        Directory.CreateDirectory(folder);
        foreach (var (path, content) in files)
            WriteFile(Path.Combine(folder, path), content);
        Directory.SetCreationTimeUtc(folder, FirstBuild.AddDays(_builds));
        return name;
    }

    private async Task<string> PublishAndFetchAsync(params (string Path, string Content)[] files)
    {
        var version = Publish(files);
        var fetched = await FetchAsync();
        fetched.Report.Status.Should().Be(OperationStatus.Success, string.Join("; ", fetched.Report.Errors));
        return version;
    }

    private static void WriteFile(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private void WriteInstall(string relative, string content) => WriteFile(Path.Combine(_install, relative), content);

    private Dictionary<string, string> Install() =>
        Directory.GetFiles(_install, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(_install, f), File.ReadAllText);

    private async Task<DeploymentState> DeploymentStateAsync()
    {
        var read = await _state.ReadAsync();
        return read.State.Deployments.TryGetValue(D.Name, out var state) ? state : new DeploymentState();
    }

    /// <summary>Every backup directory (<c>_backups\&lt;segment&gt;\&lt;backup&gt;</c>).</summary>
    private string[] BackupDirectories()
    {
        var backups = Path.Combine(_root, "_backups");
        return Directory.Exists(backups)
            ? Directory.GetDirectories(backups).SelectMany(Directory.GetDirectories).ToArray()
            : [];
    }

    private void AssertNothingChanged(params (string Path, string Content)[] install)
    {
        Install().Should().BeEquivalentTo(install.ToDictionary(f => f.Path, f => f.Content));
        _services.Calls.Should().BeEmpty();
        BackupDirectories().Should().BeEmpty();
    }

    /// <summary>The <c>operation</c> of every report in the operation log, in order (fetches only when asked for).</summary>
    private List<string> LoggedOperations(bool includeFetch = false)
    {
        var logs = Path.Combine(_app.Path, "logs");
        if (!Directory.Exists(logs))
            return [];
        return Directory.GetFiles(logs, "operations-*.log")
            .SelectMany(File.ReadAllLines)
            .Where(l => l.Length > 0)
            .Select(l => JsonDocument.Parse(l).RootElement.GetProperty("report").GetProperty("operation").GetString()!)
            .Where(o => includeFetch || o != PackageFetchCodes.Operation)
            .ToList();
    }

    private static List<string> Snapshot(string root, string except) =>
        Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories)
            .Where(e => !e.StartsWith(except, StringComparison.OrdinalIgnoreCase))
            .Select(e => Directory.Exists(e) ? e + Path.DirectorySeparatorChar : $"{e}|{File.ReadAllText(e)}")
            .ToList();

    /// <summary>Files the operation itself keeps next to the executable (state, locks, log).</summary>
    private bool IsBookkeeping(string entry) =>
        entry.StartsWith(Path.Combine(_app.Path, "deploy-state.json"), StringComparison.OrdinalIgnoreCase)
        || entry.StartsWith(Path.Combine(_app.Path, "locks"), StringComparison.OrdinalIgnoreCase)
        || entry.StartsWith(Path.Combine(_app.Path, "logs"), StringComparison.OrdinalIgnoreCase);

    private static bool IsRunning(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.WaitForExit(5000);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string Describe(OperationReport report) =>
        string.Join("; ", report.Errors.Concat(report.Warnings));

    private sealed class SyncProgress(Action<OperationProgress> handler) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => handler(value);
    }

    /// <summary>
    /// The real state store, except that a write fails (as with the state file held elsewhere): the next one once
    /// armed, and every one whose result matches <see cref="FailWhen"/>; and a read once armed.
    /// </summary>
    private sealed class FailingStateStore(IDeployStateStore inner) : IDeployStateStore
    {
        public bool FailNextUpdate { get; set; }

        public Func<DeployState, bool>? FailWhen { get; init; }

        /// <summary>The next read reports the state unreadable (its lock held past the timeout).</summary>
        public bool UnreadableNextRead { get; set; }

        public Task<DeployStateReadResult> ReadAsync(CancellationToken cancellationToken = default)
        {
            if (!UnreadableNextRead)
                return inner.ReadAsync(cancellationToken);

            UnreadableNextRead = false;
            return Task.FromResult(new DeployStateReadResult(
                new DeployState(), [new OperationMessage(OperationCodes.StateUnreadable, "lock timeout")]));
        }

        public async Task<DeployStateUpdateResult> UpdateAsync(
            Func<DeployState, DeployState> update, CancellationToken cancellationToken = default)
        {
            if (FailWhen is not null && FailWhen(update((await inner.ReadAsync(cancellationToken)).State)))
                FailNextUpdate = true;
            if (!FailNextUpdate)
                return await inner.UpdateAsync(update, cancellationToken);

            FailNextUpdate = false;
            var current = (await inner.ReadAsync(cancellationToken)).State;
            return new DeployStateUpdateResult(false, current, [], new OperationMessage(OperationCodes.StateNotSaved, "locked"));
        }
    }
}
