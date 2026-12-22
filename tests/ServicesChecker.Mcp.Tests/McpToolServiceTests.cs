using FluentAssertions;
using Moq;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;
using ServicesChecker.Infrastructure.Operations;
using ServicesChecker.Mcp.Formatting;
using ServicesChecker.Mcp.Tests.TestSupport;

namespace ServicesChecker.Mcp.Tests;

public class McpToolServiceTests : IDisposable
{
    private readonly ToolHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    private static OperationReport Report(string operation, string target, OperationStatus status, params OperationMessage[] errors) => new()
    {
        Operation = operation,
        Target = target,
        Status = status,
        StartedAt = DateTimeOffset.Now,
        FinishedAt = DateTimeOffset.Now,
        Errors = [.. errors]
    };

    // get_status

    [Fact]
    public async Task S1_GetStatus_ListsProfileAndLocalItemsWithOrigin()
    {
        _harness.Configuration.Profile = new ProfileLoadResult { State = ProfileState.Loaded, Path = @"\\server\profiles\team.json" };
        _harness.Configuration.PackagesRoot = @"D:\Packages";
        _harness.Configuration
            .WithService("AppA Service", origin: ItemOrigin.Profile)
            .WithService("http://localhost:5000/live", ServiceType.RestEndpoint, ItemOrigin.Local)
            .WithSource("appA", ItemOrigin.Profile)
            .WithDeployment("App A", "appA", ItemOrigin.LocalOverride);
        _harness.Services.Setup(s => s.GetStatusAsync("AppA Service", It.IsAny<CancellationToken>())).ReturnsAsync(ServiceStatus.Running);
        _harness.Endpoints.Setup(e => e.CheckHealthAsync("http://localhost:5000/live", It.IsAny<CancellationToken>())).ReturnsAsync(ServiceStatus.Available);
        _harness.Fetch.Setup(f => f.GetFetchedAsync("appA", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FetchedPackageInfo("appA", "id-2", "1.2.4", DateTimeOffset.Now, @"D:\Packages\appA", true));
        _harness.Deployments.Setup(d => d.GetInfoAsync("App A", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DeploymentInfo("App A", "appA", "id-1", "1.2.3", DateTimeOffset.Now, "1.2.3", true,
                "id-2", "1.2.4", DateTimeOffset.Now, NewerFetched: true, PendingBackup: false, BackupCount: 1));

        var result = await _harness.CreateService().GetStatusAsync();

        result.IsError.Should().BeFalse();
        var lines = result.Text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        lines.Should().Contain(l => l.Contains(@"\\server\profiles\team.json"));
        lines.Should().Contain(l => l.Contains(@"D:\Packages"));
        lines.Should().Contain(l => l.Contains("AppA Service") && l.Contains("Running") && l.Contains("Profile"));
        lines.Should().Contain(l => l.Contains("http://localhost:5000/live") && l.Contains("Available") && l.Contains("Local"));
        lines.Should().Contain(l => l.Contains("appA") && l.Contains("1.2.4") && l.Contains("Profile"));
        lines.Should().Contain(l => l.Contains("App A") && l.Contains("Local (overrides profile)")
                                    && l.Contains("deployed 1.2.3") && l.Contains("fetched 1.2.4") && l.Contains("Newer package fetched"));
        _harness.Configuration.RefreshRequests.Should().Equal(true);
    }

    [Fact]
    public async Task S1_GetStatus_ListsLogFilesWithPathAndOriginWithoutReadingThem()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".log");
        File.WriteAllText(path, "secret content of the log");
        try
        {
            _harness.Configuration
                .WithLogFile("app.log", path, ItemOrigin.Profile)
                .WithLogFile("other.log", @"D:\Apps\AppA\other.log", ItemOrigin.LocalOverride);

            var result = await _harness.CreateService().GetStatusAsync();

            var lines = result.Text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            lines.Should().Contain("Log files (2):");
            lines.Should().Contain($"- app.log [Profile]: {path}");
            lines.Should().Contain(@"- other.log [Local (overrides profile)]: D:\Apps\AppA\other.log");
            result.Text.Should().NotContain("secret content").And.NotContain("Nothing is configured");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task GetStatus_WritesControlAndFormattingCharactersOfEveryValueAsCodePoints()
    {
        // A right-to-left override and a line break that would start a forged list item.
        const string Bad = "a\u202Eb\n- forged";
        const string Shown = "a[U+202E]b[U+000A]- forged";
        _harness.Configuration.Profile = new ProfileLoadResult { State = ProfileState.Loaded, Path = @"D:\profile " + Bad };
        _harness.Configuration.PackagesRoot = @"D:\root " + Bad;
        _harness.Configuration
            .WithService("service " + Bad)
            .WithLogFile("log " + Bad, @"D:\logs\" + Bad)
            .WithLogFile(string.Empty, @"D:\logs\nameless " + Bad)
            .WithSource("source " + Bad)
            .WithDeployment("deployment " + Bad, "from " + Bad);
        _harness.Configuration.Problems.Add(new ConfigProblem("packages.json", "entry " + Bad, "reason " + Bad));
        _harness.Fetch.Setup(f => f.GetFetchedAsync("source " + Bad, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FetchedPackageInfo("source", "id", "version " + Bad, DateTimeOffset.Now, @"D:\Packages", true));

        var result = await _harness.CreateService().GetStatusAsync();

        result.IsError.Should().BeFalse();
        var lines = result.Text.Split(Environment.NewLine);
        lines.Should().OnlyContain(l => !l.Any(ConfigurationValidator.IsControlOrFormat) && !l.StartsWith("- forged"));
        foreach (var value in new[] { "profile", "root", "service", "log", "nameless", "source", "version", "deployment", "from", "entry", "reason" })
            result.Text.Should().Contain($"{value} {Shown}");
        result.Text.Should().Contain(@"D:\logs\" + Shown);
    }

    [Fact]
    public async Task S29_GetStatus_WithoutAnyConfiguration_ReturnsEmptyListsAndMessage()
    {
        var result = await _harness.CreateService().GetStatusAsync();

        result.IsError.Should().BeFalse();
        result.Text.Should().Contain("No profile configured.");
        result.Text.Should().Contain("Services: none");
        result.Text.Should().Contain("Log files: none");
        result.Text.Should().Contain("Package sources: none");
        result.Text.Should().Contain("Deployments: none");
        result.Text.Should().Contain("Nothing is configured");
        _harness.VerifyNoOperationCalls();
    }

    [Fact]
    public async Task GetStatus_ListsRejectedEntriesAndPendingBackup()
    {
        _harness.Configuration.WithDeployment("App A", "appA");
        _harness.Configuration.Problems.Add(new ConfigProblem("packages.json", "deployments[1]", "installDir must be absolute"));
        _harness.Deployments.Setup(d => d.GetInfoAsync("App A", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DeploymentInfo("App A", "appA", null, null, null, "1.0", false,
                null, null, null, NewerFetched: true, PendingBackup: true, BackupCount: 1));

        var result = await _harness.CreateService().GetStatusAsync();

        result.Text.Should().Contain("packages.json").And.Contain("deployments[1]").And.Contain("installDir must be absolute");
        result.Text.Should().Contain("An earlier run did not finish. Roll back first.");
    }

    // Names outside the configuration

    [Fact]
    public async Task S29_Deploy_NameOutsideConfiguration_ReturnsToolErrorWithAvailableNamesAndRunsNothing()
    {
        _harness.Configuration.WithDeployment("App A", "appA").WithDeployment("App B", "appB");

        var result = await _harness.CreateService().DeployAsync("App C", force: false, progress: null);

        result.IsError.Should().BeTrue();
        result.Text.Should().Contain("App C").And.Contain("App A, App B");
        _harness.VerifyNoOperationCalls();
    }

    [Fact]
    public async Task UpdateAndRollback_NameOutsideConfiguration_ReturnToolErrorAndRunNothing()
    {
        _harness.Configuration.WithDeployment("App A", "appA");
        var service = _harness.CreateService();

        var update = await service.UpdateAsync("Other", force: true, progress: null);
        var rollback = await service.RollbackAsync("Other", progress: null);

        update.IsError.Should().BeTrue();
        update.Text.Should().Contain("App A");
        rollback.IsError.Should().BeTrue();
        rollback.Text.Should().Contain("App A");
        _harness.VerifyNoOperationCalls();
    }

    [Fact]
    public async Task FetchPackages_OneNameOutsideConfiguration_ReturnsToolErrorAndFetchesNothing()
    {
        _harness.Configuration.WithSource("appA").WithSource("appB");

        var result = await _harness.CreateService().FetchPackagesAsync(["appA", "unknown"], force: false, progress: null);

        result.IsError.Should().BeTrue();
        result.Text.Should().Contain("unknown").And.Contain("appA, appB");
        _harness.VerifyNoOperationCalls();
    }

    [Fact]
    public async Task StartService_NameOutsideConfiguration_ReturnsToolErrorWithAvailableServices()
    {
        _harness.Configuration.WithService("AppA Service").WithService("http://localhost:5000/live", ServiceType.RestEndpoint);

        var result = await _harness.CreateService().StartServiceAsync("Spooler");

        result.IsError.Should().BeTrue();
        result.Text.Should().Contain("Spooler").And.Contain("AppA Service");
        result.Text.Should().NotContain("http://localhost:5000/live", "only Windows services can be controlled");
        _harness.VerifyNoOperationCalls();
    }

    [Fact]
    public async Task StartService_RestEndpoint_ReturnsToolError()
    {
        _harness.Configuration.WithService("http://localhost:5000/live", ServiceType.RestEndpoint);

        var result = await _harness.CreateService().StartServiceAsync("http://localhost:5000/live");

        result.IsError.Should().BeTrue();
        result.Text.Should().Contain("REST endpoint");
        _harness.VerifyNoOperationCalls();
    }

    // Operations

    [Fact]
    public async Task Deploy_WithFakeServices_ReturnsSuccessReportInEnglish()
    {
        _harness.Configuration.WithDeployment("App A", "appA");
        var report = Report(DeploymentCodes.DeployOperation, "App A", OperationStatus.Success);
        report.Steps.Add(new OperationStep(DeploymentCodes.StepStopService, ["AppA Service"], DateTimeOffset.Now, TimeSpan.FromSeconds(1.5), StepResult.Success));
        _harness.Deployments.Setup(d => d.DeployAsync("App A", true, null, It.IsAny<IProgress<OperationProgress>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(report);

        var result = await _harness.CreateService().DeployAsync("app a", force: true, progress: null);

        result.IsError.Should().BeFalse();
        result.Text.Should().Contain("Deploy").And.Contain("App A").And.Contain("Success");
        result.Text.Should().Contain("Stop service AppA Service");
        _harness.Deployments.Verify(d => d.DeployAsync("App A", true, null, It.IsAny<IProgress<OperationProgress>?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Deploy_FailedReport_IsToolErrorWithReason()
    {
        _harness.Configuration.WithDeployment("App A", "appA");
        _harness.Deployments.Setup(d => d.DeployAsync("App A", false, null, It.IsAny<IProgress<OperationProgress>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Report(DeploymentCodes.DeployOperation, "App A", OperationStatus.Failed,
                new OperationMessage(DeploymentCodes.AdminRightsRequired, "AppA Service")));

        var result = await _harness.CreateService().DeployAsync("App A", force: false, progress: null);

        result.IsError.Should().BeTrue();
        result.Text.Should().Contain("Administrator rights are required to control service AppA Service.");
    }

    [Fact]
    public async Task Deploy_RunsToTheEndRegardlessOfTheCaller_TokenCannotCancel()
    {
        _harness.Configuration.WithDeployment("App A", "appA");
        CancellationToken seen = default;
        _harness.Deployments.Setup(d => d.DeployAsync("App A", false, null, It.IsAny<IProgress<OperationProgress>?>(), It.IsAny<CancellationToken>()))
            .Callback((string _, bool _, string? _, IProgress<OperationProgress>? _, CancellationToken token) => seen = token)
            .ReturnsAsync(Report(DeploymentCodes.DeployOperation, "App A", OperationStatus.Success));

        await _harness.CreateService().DeployAsync("App A", force: false, progress: null);

        seen.CanBeCanceled.Should().BeFalse("a client that ends the session must not cut a deployment short");
    }

    [Fact]
    public async Task Update_And_Rollback_ReturnTheirReports()
    {
        _harness.Configuration.WithDeployment("App A", "appA");
        _harness.Deployments.Setup(d => d.UpdateAsync("App A", false, It.IsAny<IProgress<OperationProgress>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Report(DeploymentCodes.UpdateOperation, "App A", OperationStatus.NoChange));
        _harness.Deployments.Setup(d => d.RollbackAsync("App A", It.IsAny<IProgress<OperationProgress>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Report(DeploymentCodes.RollbackOperation, "App A", OperationStatus.Failed,
                new OperationMessage(DeploymentCodes.NoBackup, "App A")));
        var service = _harness.CreateService();

        var update = await service.UpdateAsync("App A", force: false, progress: null);
        var rollback = await service.RollbackAsync("App A", progress: null);

        update.IsError.Should().BeFalse();
        update.Text.Should().Contain("Update").And.Contain("No change");
        rollback.IsError.Should().BeTrue();
        rollback.Text.Should().Contain("There is no backup of App A to restore.");
    }

    [Fact]
    public async Task FetchPackages_WithoutNames_FetchesEverySource()
    {
        _harness.Configuration.WithSource("appA").WithSource("appB");
        _harness.Fetch.Setup(f => f.FetchAllAsync(true, It.IsAny<IProgress<OperationProgress>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new PackageFetchResult(Report(PackageFetchCodes.Operation, "appA", OperationStatus.Success), "id", "1.0", @"D:\Packages\appA"),
                new PackageFetchResult(Report(PackageFetchCodes.Operation, "appB", OperationStatus.Failed,
                    new OperationMessage(PackageFetchCodes.SourceUnavailable, @"\\server\builds\appB", "network path not found")), null, null, null)
            ]);

        var result = await _harness.CreateService().FetchPackagesAsync(null, force: true, progress: null);

        result.IsError.Should().BeTrue("one of the sources failed");
        result.Text.Should().Contain("Fetch: appA - Success").And.Contain("Fetch: appB - Failed");
        result.Text.Should().Contain(@"The folder \\server\builds\appB cannot be read: network path not found");
    }

    [Fact]
    public async Task FetchPackages_WithNames_FetchesEachNamedSourceOnce()
    {
        _harness.Configuration.WithSource("appA").WithSource("appB");
        _harness.Fetch.Setup(f => f.FetchAsync("appB", false, It.IsAny<IProgress<OperationProgress>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PackageFetchResult(Report(PackageFetchCodes.Operation, "appB", OperationStatus.NoChange), "id", "2.0", @"D:\Packages\appB"));

        var result = await _harness.CreateService().FetchPackagesAsync(["APPB", "appB"], force: false, progress: null);

        result.IsError.Should().BeFalse();
        result.Text.Should().Contain("No change");
        _harness.Fetch.Verify(f => f.FetchAsync("appB", false, It.IsAny<IProgress<OperationProgress>?>(), It.IsAny<CancellationToken>()), Times.Once);
        _harness.Fetch.Verify(f => f.FetchAllAsync(It.IsAny<bool>(), It.IsAny<IProgress<OperationProgress>?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // start_service / stop_service

    [Fact]
    public async Task StopService_Success_ReturnsStatusAfterTheStop()
    {
        _harness.Configuration.WithService("AppA Service");
        _harness.Services.Setup(s => s.TryStopAsync("AppA Service", It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceControlResult.Success);
        _harness.Services.Setup(s => s.GetStatusAsync("AppA Service", It.IsAny<CancellationToken>())).ReturnsAsync(ServiceStatus.Stopped);

        var result = await _harness.CreateService().StopServiceAsync("appa service");

        result.IsError.Should().BeFalse();
        result.Text.Should().Contain("AppA Service").And.Contain("Stopped");
    }

    [Fact]
    public async Task S29_StopService_WithoutRights_ReturnsToolErrorWithReason()
    {
        _harness.Configuration.WithService("AppA Service");
        _harness.Services.Setup(s => s.TryStopAsync("AppA Service", It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ServiceControlResult(ServiceControlOutcome.AccessDenied, "Access is denied."));
        _harness.Services.Setup(s => s.GetStatusAsync("AppA Service", It.IsAny<CancellationToken>())).ReturnsAsync(ServiceStatus.Running);

        var result = await _harness.CreateService().StopServiceAsync("AppA Service");

        result.IsError.Should().BeTrue();
        result.Text.Should().Contain("Administrator rights are required to control service AppA Service.");
        result.Text.Should().Contain("Access is denied.");
    }

    [Fact]
    public async Task StartService_Timeout_ReturnsToolError()
    {
        _harness.Configuration.WithService("AppA Service");
        _harness.Services.Setup(s => s.TryStartAsync("AppA Service", It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ServiceControlResult(ServiceControlOutcome.Timeout, "still starting"));
        _harness.Services.Setup(s => s.GetStatusAsync("AppA Service", It.IsAny<CancellationToken>())).ReturnsAsync(ServiceStatus.StartPending);

        var result = await _harness.CreateService().StartServiceAsync("AppA Service");

        result.IsError.Should().BeTrue();
        result.Text.Should().Contain("Service AppA Service did not start: still starting");
    }

    [Fact]
    public async Task StopService_ServiceOfADeploymentInProgress_ReturnsOperationInProgress()
    {
        _harness.Configuration.WithService("AppA Service").WithDeployment("App A", "appA", ItemOrigin.Local, "AppA Service");
        using var running = new FileOperationLock(_harness.App.FileSystem).TryAcquire(OperationScope.Deployment("App A")).Handle;
        running.Should().NotBeNull();

        var result = await _harness.CreateService().StopServiceAsync("AppA Service");

        result.IsError.Should().BeTrue();
        result.Text.Should().Contain("Another operation on App A is in progress.");
        _harness.VerifyNoOperationCalls();
    }

    [Fact]
    public async Task StopService_ServiceOfADeployment_HoldsTheDeploymentLockWhileStopping()
    {
        _harness.Configuration.WithService("AppA Service").WithDeployment("App A", "appA", ItemOrigin.Local, "appa service");
        bool? lockFreeDuringStop = null;
        _harness.Services.Setup(s => s.TryStopAsync("AppA Service", It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                using var probe = new FileOperationLock(_harness.App.FileSystem).TryAcquire(OperationScope.Deployment("App A")).Handle;
                lockFreeDuringStop = probe is not null;
                return ServiceControlResult.Success;
            });
        _harness.Services.Setup(s => s.GetStatusAsync("AppA Service", It.IsAny<CancellationToken>())).ReturnsAsync(ServiceStatus.Stopped);

        await _harness.CreateService().StopServiceAsync("AppA Service");

        lockFreeDuringStop.Should().BeFalse();
        using var after = new FileOperationLock(_harness.App.FileSystem).TryAcquire(OperationScope.Deployment("App A")).Handle;
        after.Should().NotBeNull("the lock is released after the stop");
    }

    // Operation log

    [Fact]
    public async Task StopService_LeavesAnEntryInTheOperationLog()
    {
        _harness.Log = new FileOperationLog(_harness.App.FileSystem, TimeProvider.System);
        _harness.Configuration.WithService("AppA Service");
        _harness.Services.Setup(s => s.TryStopAsync("AppA Service", It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceControlResult.Success);
        _harness.Services.Setup(s => s.GetStatusAsync("AppA Service", It.IsAny<CancellationToken>())).ReturnsAsync(ServiceStatus.Stopped);

        await _harness.CreateService().StopServiceAsync("AppA Service");

        var logs = Directory.GetFiles(_harness.App.Combine("logs"), $"operations-{DateTime.Now:yyyyMMdd}*.log");
        logs.Should().NotBeEmpty();
        var content = string.Concat(logs.Select(File.ReadAllText));
        content.Should().Contain("mcp:stop_service").And.Contain("AppA Service");
    }

    [Fact]
    public async Task EveryToolCall_IsLoggedWithNameArgumentsAndStatus_WithoutRepeatingTheOperationReport()
    {
        _harness.Configuration.WithDeployment("App A", "appA");
        var report = Report(DeploymentCodes.DeployOperation, "App A", OperationStatus.Warning);
        report.Steps.Add(new OperationStep(DeploymentCodes.StepCopyFiles, [@"D:\Apps\App A"], DateTimeOffset.Now, TimeSpan.Zero, StepResult.Success));
        _harness.Deployments.Setup(d => d.DeployAsync("App A", true, null, It.IsAny<IProgress<OperationProgress>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(report);
        var service = _harness.CreateService();

        await service.DeployAsync("App A", force: true, progress: null);
        await service.DeployAsync("Unknown", force: false, progress: null);
        await service.GetStatusAsync();

        var entries = _harness.Recorded.Reports;
        entries.Select(e => e.Operation).Should().Equal("mcp:deploy", "mcp:deploy", "mcp:get_status");
        entries[0].Target.Should().Be("App A");
        entries[0].Status.Should().Be(OperationStatus.Warning);
        entries[0].Steps.Should().ContainSingle().Which.Arguments.Should().Equal("name=App A", "force=true");
        entries[1].Status.Should().Be(OperationStatus.Failed);
        entries[1].Errors.Should().ContainSingle();
        entries[2].Status.Should().Be(OperationStatus.Success);
    }

    [Fact]
    public async Task RefusedToolCalls_AreLoggedWithCodesAndNamesOnly()
    {
        _harness.Configuration
            .WithDeployment("App A", "appA")
            .WithSource("appA")
            .WithService("AppA Service")
            .WithService("http://localhost:5000/live", ServiceType.RestEndpoint);
        _harness.Deployments.Setup(d => d.UpdateAsync("App A", false, It.IsAny<IProgress<OperationProgress>?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("broken"));
        var service = _harness.CreateService();

        await service.DeployAsync("App C", force: false, progress: null);
        await service.FetchPackagesAsync(["other"], force: false, progress: null);
        await service.StartServiceAsync("Spooler");
        await service.StopServiceAsync("http://localhost:5000/live");
        await service.UpdateAsync("App A", force: false, progress: null);
        _harness.Tracker.BeginShutdown();
        await service.RollbackAsync("App A", progress: null);

        _harness.Recorded.Reports.Select(r => r.Errors.Single()).Should().Equal(
            new OperationMessage(McpCodes.UnknownDeployment, "App C", "App A"),
            new OperationMessage(McpCodes.UnknownSource, "other", "appA"),
            new OperationMessage(McpCodes.UnknownService, "Spooler", "AppA Service"),
            new OperationMessage(McpCodes.NotAWindowsService, "http://localhost:5000/live", "AppA Service"),
            new OperationMessage(DeploymentCodes.UnexpectedError, "broken"),
            new OperationMessage(McpCodes.ShuttingDown));
    }

    [Fact]
    public async Task RefusedToolCall_NoNameConfigured_ListsNoneAsADash()
    {
        var result = await _harness.CreateService().DeployAsync("App C", force: false, progress: null);

        _harness.Recorded.Reports.Single().Errors.Should().Equal(new OperationMessage(McpCodes.UnknownDeployment, "App C", "-"));
        result.Text.Should().Be(ReportTextFormatter.Message(new OperationMessage(McpCodes.UnknownDeployment, "App C", "-")));
    }

    [Fact]
    public async Task CancelledToolCall_IsStillLoggedAsCancelled()
    {
        _harness.Configuration.WithService("AppA Service");
        using var cancellation = new CancellationTokenSource();
        _harness.Services.Setup(s => s.GetStatusAsync("AppA Service", It.IsAny<CancellationToken>()))
            .Returns<string, CancellationToken>((_, token) =>
            {
                cancellation.Cancel();
                token.ThrowIfCancellationRequested();
                return Task.FromResult(ServiceStatus.Running);
            });

        var act = () => _harness.CreateService().GetStatusAsync(cancellation.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        var entry = _harness.Recorded.Reports.Should().ContainSingle().Subject;
        entry.Operation.Should().Be("mcp:get_status");
        entry.Status.Should().Be(OperationStatus.Failed);
        entry.Errors.Should().ContainSingle().Which.Code.Should().Be(DeploymentCodes.Cancelled);
    }

    // Shutdown

    [Fact]
    public async Task Call_AfterShutdownBegan_IsRejectedWithoutRunning()
    {
        _harness.Configuration.WithDeployment("App A", "appA");
        _harness.Tracker.BeginShutdown();

        var result = await _harness.CreateService().DeployAsync("App A", force: false, progress: null);

        result.IsError.Should().BeTrue();
        result.Text.Should().Contain("shutting down");
        _harness.VerifyNoOperationCalls();
    }

    [Fact]
    public async Task Shutdown_WaitsForTheRunningOperation()
    {
        _harness.Configuration.WithDeployment("App A", "appA");
        var release = new TaskCompletionSource<OperationReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.Deployments.Setup(d => d.DeployAsync("App A", false, null, It.IsAny<IProgress<OperationProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                started.TrySetResult();
                return release.Task;
            });

        var deploy = _harness.CreateService().DeployAsync("App A", force: false, progress: null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        _harness.Tracker.BeginShutdown();
        var idle = _harness.Tracker.WaitForIdleAsync();

        await Task.Delay(200);
        idle.IsCompleted.Should().BeFalse("the deployment is still running");

        release.SetResult(Report(DeploymentCodes.DeployOperation, "App A", OperationStatus.Success));
        await idle.WaitAsync(TimeSpan.FromSeconds(10));
        (await deploy).IsError.Should().BeFalse();
    }
}
