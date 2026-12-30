using System.Globalization;
using FluentAssertions;
using Moq;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.UI.Resources;
using ServicesChecker.UI.Tests.TestDoubles;

namespace ServicesChecker.UI.Tests.ViewModels;

public class PackagesTabViewModelTests
{
    private readonly PackagesTabHarness _harness = new();

    [Fact]
    public async Task Load_NoEntries_ShowsTheEmptyState()
    {
        var tab = await _harness.CreateAsync();

        tab.IsEmpty.Should().BeTrue();
        tab.IsPackagesRootMissing.Should().BeFalse();
    }

    [Fact]
    public async Task Load_ItemsShowOriginVersionsAndNewerIndicatorFromTheState()
    {
        _harness.WithSource("App A", ItemOrigin.Profile).WithDeployment("App A", ItemOrigin.LocalOverride);
        _harness.Infos["App A"] = PackagesTabHarness.Info("App A", deployed: "1.0", fetched: "1.1", newer: true);
        _harness.Fetch.Setup(x => x.GetFetchedAsync("App A", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FetchedPackageInfo("App A", "id", "1.1", DateTimeOffset.Now, @"D:\Packages\App A", true));

        var tab = await _harness.CreateAsync();

        tab.IsEmpty.Should().BeFalse();
        var source = tab.Sources.Should().ContainSingle().Which;
        source.OriginText.Should().Be(Strings.OriginProfile);
        source.Location.Should().Be(@"\\server\builds\App A");
        source.FetchedVersion.Should().Be("1.1");
        var deployment = tab.Deployments.Should().ContainSingle().Which;
        deployment.OriginText.Should().Be(Strings.OriginLocalOverride);
        deployment.InstallDir.Should().Be(@"D:\Apps\App A");
        deployment.DeployedVersion.Should().Be("1.0");
        deployment.FetchedVersion.Should().Be("1.1");
        deployment.IsNewerFetched.Should().BeTrue();
        deployment.NeedsRollback.Should().BeFalse();
    }

    [Fact]
    public async Task Load_PendingBackup_OffersRollback()
    {
        _harness.WithDeployment("App A");
        _harness.Infos["App A"] = PackagesTabHarness.Info("App A", newer: false, pending: true);

        var tab = await _harness.CreateAsync();

        var deployment = tab.Deployments.Single();
        deployment.NeedsRollback.Should().BeTrue();
        deployment.IsNewerFetched.Should().BeFalse();
        deployment.RollbackCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task Load_PackagesRootNotSet_ShowsAMessageAndDisablesActions()
    {
        _harness.PackagesRoot = null;
        _harness.WithSource("App A").WithDeployment("App A");
        _harness.Infos["App A"] = PackagesTabHarness.Info("App A");

        var tab = await _harness.CreateAsync();

        tab.IsPackagesRootMissing.Should().BeTrue();
        tab.FetchAllCommand.CanExecute(null).Should().BeFalse();
        tab.Sources.Single().FetchCommand.CanExecute(null).Should().BeFalse();
        var deployment = tab.Deployments.Single();
        deployment.UpdateCommand.CanExecute(null).Should().BeFalse();
        deployment.DeployCommand.CanExecute(null).Should().BeFalse();
        deployment.RollbackCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task Load_RejectedEntries_AreListedWithTheirReason()
    {
        _harness.Problems.Add(new ConfigProblem("packages.json", "App B", "installDir is not absolute"));

        var tab = await _harness.CreateAsync();

        tab.ConfigurationProblems.Should().ContainSingle()
            .Which.Should().Contain("packages.json").And.Contain("App B").And.Contain("installDir is not absolute");
    }

    [Fact]
    public async Task Load_ConfigurationThrows_ShowsAnError()
    {
        _harness.Configuration.Setup(x => x.GetAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("disk gone"));

        var tab = await _harness.CreateAsync();

        tab.ErrorMessage.Should().Contain("disk gone");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fetch_CallsTheServiceWithForceAndShowsTheReport(bool force)
    {
        _harness.WithSource("App A");
        var report = PackagesTabHarness.Report(PackageFetchCodes.Operation, "App A");
        _harness.Fetch.Setup(x => x.FetchAsync("App A", force, It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PackageFetchResult(report, "id", "1.1", null));
        var tab = await _harness.CreateAsync();
        tab.ForceFetch = force;

        await tab.Sources.Single().FetchCommand.ExecuteAsync(null);

        var shown = tab.Reports.Should().ContainSingle().Which;
        shown.Title.Should().Contain("App A");
        shown.StatusText.Should().Be(Strings.Status_Success);
        tab.Sources.Single().StatusText.Should().Be(Strings.Status_Success);
        tab.Sources.Single().IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task FetchAll_ShowsOneReportPerSource()
    {
        _harness.WithSource("App A").WithSource("App B");
        _harness.Fetch.Setup(x => x.FetchAllAsync(false, It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new PackageFetchResult(PackagesTabHarness.Report(PackageFetchCodes.Operation, "App A"), null, null, null),
                new PackageFetchResult(PackagesTabHarness.Report(PackageFetchCodes.Operation, "App B", OperationStatus.Failed), null, null, null)
            ]);
        var tab = await _harness.CreateAsync();

        await tab.FetchAllCommand.ExecuteAsync(null);

        tab.Reports.Should().HaveCount(2);
        tab.Sources.Select(s => s.StatusText).Should().Equal(Strings.Status_Success, Strings.Status_Failed);
    }

    [Fact]
    public async Task Cancel_DuringAFetch_CancelsTheToken()
    {
        _harness.WithSource("App A");
        var started = new TaskCompletionSource();
        _harness.Fetch.Setup(x => x.FetchAsync("App A", false, It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, bool _, IProgress<OperationProgress>? _, CancellationToken token) =>
            {
                started.SetResult();
                await Task.Delay(Timeout.Infinite, token).ContinueWith(_ => { }, TaskScheduler.Default);
                var report = PackagesTabHarness.Report(PackageFetchCodes.Operation, "App A", OperationStatus.Failed);
                report.Errors.Add(new OperationMessage(PackageFetchCodes.Cancelled));
                return new PackageFetchResult(report, null, null, null);
            });
        var tab = await _harness.CreateAsync();
        var source = tab.Sources.Single();
        var run = source.FetchCommand.ExecuteAsync(null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        source.CancelCommand.CanExecute(null).Should().BeTrue();
        source.CancelCommand.Execute(null);
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        tab.Reports.Single().Errors.Should().Equal(Strings.Message_cancelled);
        source.CancelCommand.CanExecute(null).Should().BeFalse();
    }

    [Theory]
    [InlineData("deploy")]
    [InlineData("update")]
    [InlineData("rollback")]
    public async Task ActionThatStopsServices_WithoutConfirmation_CallsNothing(string action)
    {
        var tab = await DeploymentTabAsync();

        await ExecuteAsync(tab.Deployments.Single(), action);

        tab.Confirmation.Should().NotBeNull();
        VerifyNoOperation();

        tab.CancelConfirmationCommand.Execute(null);

        tab.Confirmation.Should().BeNull();
        VerifyNoOperation();
    }

    [Fact]
    public async Task Confirmation_ListsTheServicesAndThePostDeployCommand()
    {
        var tab = await DeploymentTabAsync();

        await tab.Deployments.Single().DeployCommand.ExecuteAsync(null);

        var confirmation = tab.Confirmation!;
        confirmation.Title.Should().Contain("App A");
        confirmation.Services.Should().Equal("Svc A", "Svc B");
        confirmation.CommandLine.Should().Contain(@"D:\Apps\migrate.exe").And.Contain("--all");
    }

    [Theory]
    [InlineData("installDir")]
    [InlineData("closeProcesses")]
    [InlineData("killOnStopTimeout")]
    [InlineData("excludeFiles")]
    [InlineData("source")]
    [InlineData("packagesRoot")]
    public async Task Reload_ChangeOfWhatTheConfirmationAuthorizes_DismissesIt(string changed)
    {
        var tab = await ConfirmableTabAsync();
        await tab.Deployments.Single().DeployCommand.ExecuteAsync(null);

        ChangeConfiguration(changed);
        await tab.RefreshCommand.ExecuteAsync(null);

        tab.Confirmation.Should().BeNull();
    }

    [Fact]
    public async Task Reload_UnchangedConfiguration_KeepsTheConfirmation()
    {
        var tab = await ConfirmableTabAsync();
        await tab.Deployments.Single().DeployCommand.ExecuteAsync(null);
        var shown = tab.Confirmation;

        await tab.RefreshCommand.ExecuteAsync(null);

        tab.Confirmation.Should().BeSameAs(shown);
    }

    [Theory]
    [InlineData("deploy")]
    [InlineData("update")]
    [InlineData("rollback")]
    public async Task Confirm_ConfigurationChangedSinceItWasShown_RunsNothing(string action)
    {
        var tab = await ConfirmableTabAsync();
        await ExecuteAsync(tab.Deployments.Single(), action);

        // No reload in between: a configuration file edited by hand raises no event.
        ChangeConfiguration("installDir");
        await tab.ConfirmCommand.ExecuteAsync(null);

        VerifyNoOperation();
        tab.ErrorMessage.Should().NotBeNullOrEmpty();
        tab.Deployments.Single().InstallDir.Should().Be(@"D:\Other\App A");
        tab.Deployments.Single().IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task Confirmation_ShowsTheInstallFolderTheSourceAndTheProcessesToKill()
    {
        var tab = await ConfirmableTabAsync();
        ChangeConfiguration("killOnStopTimeout");
        await tab.RefreshCommand.ExecuteAsync(null);

        await tab.Deployments.Single().DeployCommand.ExecuteAsync(null);

        var confirmation = tab.Confirmation!;
        confirmation.InstallDirText.Should().Contain(@"D:\Apps\App A");
        confirmation.SourceText.Should().Contain(@"\\server\builds\App A");
        confirmation.KillText.Should().Contain("worker");
        confirmation.CloseText.Should().BeNull("no program is configured to be closed");
    }

    [Theory]
    [InlineData("deploy")]
    [InlineData("update")]
    [InlineData("rollback")]
    public async Task Confirmation_NamesTheProgramsToCloseAndWarnsAboutUnsavedWork(string action)
    {
        var tab = await ConfirmableTabAsync();
        ChangeConfiguration("closeProcesses");
        await tab.RefreshCommand.ExecuteAsync(null);

        await ExecuteAsync(tab.Deployments.Single(), action);

        tab.Confirmation!.CloseText.Should().Contain("AppA.exe, AppA.Tool.exe").And.Contain("unsaved work");
    }

    [Fact]
    public async Task Confirmation_ForDeploy_ShowsTheFetchedPackageThatWillBeDeployed()
    {
        var tab = await ConfirmableTabAsync();
        _harness.Infos["App A"] = PackagesTabHarness.Info("App A", fetched: "2.7.1");
        await tab.RefreshCommand.ExecuteAsync(null);

        await tab.Deployments.Single().DeployCommand.ExecuteAsync(null);

        tab.Confirmation!.SourceText.Should().Be(string.Format(
            CultureInfo.CurrentCulture, Strings.PackagesConfirmFetchedPackage, "2.7.1", @"\\server\builds\App A"));
    }

    [Fact]
    public async Task Confirmation_ForUpdate_ShowsTheSourceItFetchesFrom()
    {
        var tab = await ConfirmableTabAsync();

        await tab.Deployments.Single().UpdateCommand.ExecuteAsync(null);

        tab.Confirmation!.SourceText.Should().Be(string.Format(
            CultureInfo.CurrentCulture, Strings.PackagesConfirmSource, @"\\server\builds\App A"));
    }

    [Fact]
    public async Task Deploy_Confirmed_PassesTheFetchedPackageItShowed()
    {
        var tab = await ConfirmableTabAsync();
        _harness.Deployments.Setup(x => x.DeployAsync("App A", false, It.IsAny<string?>(), It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(PackagesTabHarness.Report(DeploymentCodes.DeployOperation, "App A"));
        await tab.Deployments.Single().DeployCommand.ExecuteAsync(null);

        // Fetched again (for example by the MCP server) after the confirmation was shown, without a reload.
        _harness.Infos["App A"] = PackagesTabHarness.Info("App A", fetched: "1.2");
        await tab.ConfirmCommand.ExecuteAsync(null);

        _harness.Deployments.Verify(x => x.DeployAsync("App A", false, "1.1", It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Deploy_Confirmed_NothingFetched_PassesAnEmptyPackage()
    {
        var tab = await ConfirmableTabAsync();
        _harness.Infos["App A"] = PackagesTabHarness.Info("App A", fetched: null);
        await tab.RefreshCommand.ExecuteAsync(null);
        await tab.Deployments.Single().DeployCommand.ExecuteAsync(null);

        await tab.ConfirmCommand.ExecuteAsync(null);

        _harness.Deployments.Verify(x => x.DeployAsync("App A", false, "", It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Reload_FetchedPackageChanged_DismissesADeployConfirmation()
    {
        var tab = await ConfirmableTabAsync();
        await tab.Deployments.Single().DeployCommand.ExecuteAsync(null);

        _harness.Infos["App A"] = PackagesTabHarness.Info("App A", fetched: "1.2");
        await tab.RefreshCommand.ExecuteAsync(null);

        tab.Confirmation.Should().BeNull();
    }

    [Fact]
    public async Task Reload_WholeFolderFetchedAgain_DismissesADeployConfirmation()
    {
        var tab = await ConfirmableTabAsync();
        _harness.Infos["App A"] = PackagesTabHarness.Info("App A", fetched: null, fetchId: "fetch-1");
        await tab.RefreshCommand.ExecuteAsync(null);
        await tab.Deployments.Single().DeployCommand.ExecuteAsync(null);
        tab.Confirmation!.Package.Should().Be("fetch-1");

        // A package without identity or version: only the fetch id tells the new fetch apart.
        _harness.Infos["App A"] = PackagesTabHarness.Info("App A", fetched: null, fetchId: "fetch-2");
        await tab.RefreshCommand.ExecuteAsync(null);

        tab.Confirmation.Should().BeNull();
    }

    [Theory]
    [InlineData("deploy")]
    [InlineData("update")]
    public async Task Confirmation_WritesHiddenCharactersOfConfiguredAndPackageValuesAsCodes(string action)
    {
        const string name = "App\u202EA";
        _harness.Sources.Add(new ConfigItem<PackageSource>(
            new PackageSource { Name = name, Source = "\\\\server\\builds\u200B\\app", Target = "app" }, ItemOrigin.Profile));
        _harness.DeploymentItems.Add(new ConfigItem<Deployment>(
            new Deployment
            {
                Name = name,
                From = name,
                InstallDir = "D:\\Apps\\\u202Epp",
                StopServices = ["Svc\nB"],
                CloseProcesses = ["viewer\u202E", "editor"],
                KillOnStopTimeout = ["worker\U000E0041", "host"],
                PostDeploy = new PostDeployCommand { Command = "D:\\Apps\\run\u2066.exe", Args = "--all\u2028" }
            },
            ItemOrigin.Profile));
        _harness.Infos[name] = PackagesTabHarness.Info(name, fetched: "1.\u200F2");
        var tab = await _harness.CreateAsync();

        await ExecuteAsync(tab.Deployments.Single(), action);

        var confirmation = tab.Confirmation!;
        confirmation.Title.Should().Contain("App[U+202E]A");
        confirmation.InstallDirText.Should().Contain(@"D:\Apps\[U+202E]pp");
        confirmation.Services.Should().Equal("Svc[U+000A]B");
        confirmation.CloseText.Should().Contain("viewer[U+202E], editor");
        confirmation.KillText.Should().Contain("worker[U+E0041], host");
        confirmation.CommandText.Should().Contain(@"D:\Apps\run[U+2066].exe --all[U+2028]");
        confirmation.SourceText.Should().Contain(@"\\server\builds[U+200B]\app");
        if (action == "deploy")
            confirmation.SourceText.Should().Contain("1.[U+200F]2");
    }

    [Fact]
    public async Task Confirmation_ForRollback_DoesNotMentionThePostDeployCommand()
    {
        var tab = await DeploymentTabAsync();

        await tab.Deployments.Single().RollbackCommand.ExecuteAsync(null);

        tab.Confirmation!.CommandLine.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Deploy_Confirmed_CallsDeployWithTheForceOption(bool force)
    {
        var tab = await DeploymentTabAsync();
        _harness.Deployments.Setup(x => x.DeployAsync("App A", force, It.IsAny<string?>(), It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(PackagesTabHarness.Report(DeploymentCodes.DeployOperation, "App A"));
        var deployment = tab.Deployments.Single();
        deployment.Force = force;

        await deployment.DeployCommand.ExecuteAsync(null);
        await tab.ConfirmCommand.ExecuteAsync(null);

        _harness.Deployments.Verify(x => x.DeployAsync("App A", force, It.IsAny<string?>(), It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()), Times.Once);
        tab.Confirmation.Should().BeNull();
        tab.Reports.Should().ContainSingle();
    }

    [Fact]
    public async Task UpdateAndRollback_Confirmed_CallTheirServices()
    {
        var tab = await DeploymentTabAsync();
        _harness.Deployments.Setup(x => x.UpdateAsync("App A", false, It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(PackagesTabHarness.Report(DeploymentCodes.UpdateOperation, "App A"));
        _harness.Deployments.Setup(x => x.RollbackAsync("App A", It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(PackagesTabHarness.Report(DeploymentCodes.RollbackOperation, "App A"));
        var deployment = tab.Deployments.Single();

        await deployment.UpdateCommand.ExecuteAsync(null);
        await tab.ConfirmCommand.ExecuteAsync(null);
        await deployment.RollbackCommand.ExecuteAsync(null);
        await tab.ConfirmCommand.ExecuteAsync(null);

        _harness.Deployments.Verify(x => x.UpdateAsync("App A", false, It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()), Times.Once);
        _harness.Deployments.Verify(x => x.RollbackAsync("App A", It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RunningOperation_DisablesItsOwnButtonsOnly()
    {
        _harness.WithDeployment("App A").WithDeployment("App B").WithSource("App A");
        _harness.Infos["App A"] = PackagesTabHarness.Info("App A");
        _harness.Infos["App B"] = PackagesTabHarness.Info("App B");
        var gate = new TaskCompletionSource<OperationReport>();
        _harness.Deployments.Setup(x => x.DeployAsync("App A", false, It.IsAny<string?>(), It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()))
            .Returns(gate.Task);
        var tab = await _harness.CreateAsync();
        var first = tab.Deployments[0];
        var second = tab.Deployments[1];
        await first.DeployCommand.ExecuteAsync(null);

        var run = tab.ConfirmCommand.ExecuteAsync(null);
        await Wait.UntilAsync(() => first.IsBusy);

        tab.HasRunningOperation.Should().BeTrue();
        first.DeployCommand.CanExecute(null).Should().BeFalse();
        first.UpdateCommand.CanExecute(null).Should().BeFalse();
        first.RollbackCommand.CanExecute(null).Should().BeFalse();
        second.DeployCommand.CanExecute(null).Should().BeTrue();
        tab.Sources.Single().FetchCommand.CanExecute(null).Should().BeTrue();

        await tab.RefreshCommand.ExecuteAsync(null);
        tab.Deployments[0].Should().BeSameAs(first, "a reload keeps the row of a running operation");
        first.IsBusy.Should().BeTrue();

        gate.SetResult(PackagesTabHarness.Report(DeploymentCodes.DeployOperation, "App A"));
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        first.DeployCommand.CanExecute(null).Should().BeTrue();
        tab.HasRunningOperation.Should().BeFalse();
    }

    [Theory]
    [InlineData(DeploymentCodes.StepCloseProcesses)]
    [InlineData(DeploymentCodes.StepStopService)]
    public async Task Progress_IsShownAsTheStatusAndCancelEndsWhenProgramsAreClosedOrServicesStopped(string step)
    {
        var tab = await DeploymentTabAsync();
        var gate = new TaskCompletionSource<OperationReport>();
        IProgress<OperationProgress>? progress = null;
        _harness.Deployments.Setup(x => x.DeployAsync("App A", false, It.IsAny<string?>(), It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()))
            .Returns((string _, bool _, string? _, IProgress<OperationProgress>? p, CancellationToken _) =>
            {
                progress = p;
                return gate.Task;
            });
        var deployment = tab.Deployments.Single();
        await deployment.DeployCommand.ExecuteAsync(null);
        var run = tab.ConfirmCommand.ExecuteAsync(null);
        await Wait.UntilAsync(() => progress is not null);
        deployment.CancelCommand.CanExecute(null).Should().BeTrue();

        progress!.Report(new OperationProgress("App A", step, ["AppA"]));
        await Wait.UntilAsync(() => deployment.StatusText.Contains("AppA"));

        deployment.CancelCommand.CanExecute(null).Should().BeFalse("cancellation is ignored from this step on");

        gate.SetResult(PackagesTabHarness.Report(DeploymentCodes.DeployOperation, "App A"));
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        deployment.StatusText.Should().Be(Strings.Status_Success);
    }

    [Fact]
    public async Task Report_ShowsStepsDifferencesCommandOutputAndOperationInProgressAsAnError()
    {
        var tab = await DeploymentTabAsync();
        var report = PackagesTabHarness.Report(DeploymentCodes.DeployOperation, "App A", OperationStatus.Failed);
        report.Errors.Add(new OperationMessage(OperationCodes.OperationInProgress, "App A"));
        report.Warnings.Add(new OperationMessage(DeploymentCodes.ServiceNotStarted, "Svc A", "timeout"));
        report.Steps.Add(new OperationStep(DeploymentCodes.StepStopService, ["Svc A"], DateTimeOffset.Now, TimeSpan.FromSeconds(1), StepResult.Success));
        report.FileDifferences.Add(new FileDifference("app.config", @"D:\Packages\App A\app.config", @"D:\Apps\App A\app.config", ["- old", "+ new"], false));
        report.CommandOutput.AddRange(["migrating", "boom"]);
        _harness.Deployments.Setup(x => x.DeployAsync("App A", false, It.IsAny<string?>(), It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(report);

        await tab.Deployments.Single().DeployCommand.ExecuteAsync(null);
        await tab.ConfirmCommand.ExecuteAsync(null);

        var shown = tab.Reports.Single();
        shown.IsFailed.Should().BeTrue();
        shown.Errors.Should().ContainSingle().Which.Should().Contain("App A").And.NotContain(OperationCodes.OperationInProgress);
        shown.Warnings.Should().ContainSingle().Which.Should().Contain("Svc A").And.Contain("timeout");
        shown.Steps.Should().ContainSingle().Which.Should().Contain("Svc A");
        var difference = shown.Differences.Should().ContainSingle().Which;
        difference.Header.Should().Contain("app.config");
        difference.Text.Should().Contain("- old").And.Contain("+ new");
        shown.CommandOutput.Should().Contain("migrating").And.Contain("boom");
        tab.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task Operation_ServiceThrows_ShowsAnErrorAndFreesTheRow()
    {
        var tab = await DeploymentTabAsync();
        _harness.Deployments.Setup(x => x.DeployAsync("App A", false, It.IsAny<string?>(), It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("unexpected"));

        await tab.Deployments.Single().DeployCommand.ExecuteAsync(null);
        await tab.ConfirmCommand.ExecuteAsync(null);

        tab.ErrorMessage.Should().Contain("unexpected");
        tab.Deployments.Single().IsBusy.Should().BeFalse();
    }

    private async Task<ServicesChecker.UI.ViewModels.PackagesTabViewModel> DeploymentTabAsync()
    {
        _harness.WithDeployment("App A", postDeploy: new PostDeployCommand { Command = @"D:\Apps\migrate.exe", Args = "--all" });
        _harness.Infos["App A"] = PackagesTabHarness.Info("App A");
        return await _harness.CreateAsync();
    }

    private async Task<ServicesChecker.UI.ViewModels.PackagesTabViewModel> ConfirmableTabAsync()
    {
        _harness.WithSource("App A");
        return await DeploymentTabAsync();
    }

    /// <summary>Changes the configuration as a reload would see it: new objects with one difference.</summary>
    private void ChangeConfiguration(string changed)
    {
        var deployment = _harness.DeploymentItems[0].Item;
        var source = _harness.Sources[0].Item;
        if (changed == "packagesRoot")
        {
            _harness.PackagesRoot = @"D:\OtherPackages";
            return;
        }

        _harness.DeploymentItems[0] = new ConfigItem<Deployment>(
            new Deployment
            {
                Name = deployment.Name,
                From = deployment.From,
                InstallDir = changed == "installDir" ? @"D:\Other\App A" : deployment.InstallDir,
                StopServices = deployment.StopServices,
                PostDeploy = deployment.PostDeploy,
                CloseProcesses = changed == "closeProcesses" ? ["AppA.exe", "AppA.Tool.exe"] : deployment.CloseProcesses,
                KillOnStopTimeout = changed == "killOnStopTimeout" ? ["worker"] : deployment.KillOnStopTimeout,
                ExcludeFiles = changed == "excludeFiles" ? ["app.config"] : deployment.ExcludeFiles
            },
            ItemOrigin.Local);
        if (changed == "source")
        {
            _harness.Sources[0] = new ConfigItem<PackageSource>(
                new PackageSource { Name = source.Name, Source = @"\\server\other\App A", Target = source.Target },
                ItemOrigin.Local);
        }
    }

    private static Task ExecuteAsync(ServicesChecker.UI.ViewModels.DeploymentItemViewModel item, string action) => action switch
    {
        "deploy" => item.DeployCommand.ExecuteAsync(null),
        "update" => item.UpdateCommand.ExecuteAsync(null),
        _ => item.RollbackCommand.ExecuteAsync(null)
    };

    private void VerifyNoOperation()
    {
        _harness.Deployments.Verify(x => x.DeployAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<string?>(), It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()), Times.Never);
        _harness.Deployments.Verify(x => x.UpdateAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()), Times.Never);
        _harness.Deployments.Verify(x => x.RollbackAsync(It.IsAny<string>(), It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
