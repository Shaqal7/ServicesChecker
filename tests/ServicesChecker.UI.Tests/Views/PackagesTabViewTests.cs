using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using Moq;
using ServicesChecker.Domain.Entities;
using ServicesChecker.UI.Resources;
using ServicesChecker.UI.Tests.TestDoubles;
using ServicesChecker.UI.Views;

namespace ServicesChecker.UI.Tests.Views;

public class PackagesTabViewTests
{
    [AvaloniaFact]
    public async Task View_ShowsItemsReportAndConfirmationWithTextsFromResources()
    {
        var harness = new PackagesTabHarness().WithSource("App A").WithDeployment("App A");
        harness.Infos["App A"] = PackagesTabHarness.Info("App A");
        var report = PackagesTabHarness.Report(DeploymentCodes.DeployOperation, "App A");
        report.CommandOutput.Add("command says hello");
        harness.Deployments.Setup(x => x.DeployAsync("App A", false, It.IsAny<string?>(), It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(report);
        var viewModel = await harness.CreateAsync();
        var window = new Window { Width = 800, Height = 600 };
        // The headless test application has no theme: add one before the content is attached, else item
        // controls get no template.
        window.Styles.Add(new FluentTheme());
        window.Content = new PackagesTabView { DataContext = viewModel };
        window.Show();

        Texts(window).Should().Contain([Strings.PackagesSourcesHeader, Strings.PackagesDeploymentsHeader, "App A"]);

        await viewModel.Deployments.Single().DeployCommand.ExecuteAsync(null);
        var confirmation = viewModel.Confirmation!;
        Texts(window).Should().Contain(
            [Strings.PackagesConfirm, Strings.PackagesCancel, "Svc A", confirmation.InstallDirText]);

        await viewModel.ConfirmCommand.ExecuteAsync(null);
        Texts(window).Should().Contain("command says hello");
        window.Close();
    }

    [AvaloniaFact]
    public async Task View_WithoutAnyEntries_ShowsOnlyTheInstructionAndRefresh()
    {
        var viewModel = await new PackagesTabHarness().CreateAsync();
        var window = new Window { Width = 800, Height = 600 };
        window.Styles.Add(new FluentTheme());
        window.Content = new PackagesTabView { DataContext = viewModel };
        window.Show();

        var texts = Texts(window);

        texts.Should().Contain(Strings.PackagesEmpty).And.Contain(Strings.PackagesRefresh);
        texts.Should().NotContain([Strings.PackagesSourcesHeader, Strings.PackagesDeploymentsHeader,
            Strings.PackagesFetchAll, Strings.PackagesForce]);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Operation_RunsOffTheUiThreadAndUpdatesTheViewModelOnIt()
    {
        var harness = new PackagesTabHarness().WithSource("App A");
        bool? serviceOnUiThread = null;
        harness.Fetch.Setup(x => x.FetchAsync("App A", false, It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                serviceOnUiThread = Dispatcher.UIThread.CheckAccess();
                return new PackageFetchResult(PackagesTabHarness.Report(PackageFetchCodes.Operation, "App A"), null, null, null);
            });
        var viewModel = await harness.CreateAsync();
        var changesOffUiThread = 0;
        viewModel.Reports.CollectionChanged += (_, _) => changesOffUiThread += Dispatcher.UIThread.CheckAccess() ? 0 : 1;
        viewModel.Sources.Single().PropertyChanged += (_, _) => changesOffUiThread += Dispatcher.UIThread.CheckAccess() ? 0 : 1;

        await viewModel.Sources.Single().FetchCommand.ExecuteAsync(null);

        serviceOnUiThread.Should().BeFalse();
        changesOffUiThread.Should().Be(0);
        viewModel.Reports.Should().ContainSingle();
    }

    [Fact]
    public void ViewMarkup_HasNoLiteralTexts()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "ServicesChecker.sln")))
            directory = directory.Parent;
        var markup = File.ReadAllText(Path.Combine(directory!.FullName, "src", "ServicesChecker.UI", "Views", "PackagesTabView.axaml"));

        Regex.Matches(markup, @"\s(Text|Content|Header|Watermark|ToolTip\.Tip)=""(?!\{)[^""]*\p{L}[^""]*""")
            .Select(m => m.Value.Trim()).Should().BeEmpty();
    }

    private static List<string?> Texts(Window window)
    {
        // Item templates are realized by a layout pass.
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
    }
}
