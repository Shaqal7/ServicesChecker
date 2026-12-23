using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using Moq;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.UI.Resources;
using ServicesChecker.UI.Tests.TestDoubles;
using ServicesChecker.UI.ViewModels;
using ServicesChecker.UI.Views;

namespace ServicesChecker.UI.Tests.Views;

/// <summary>Closing the window never ends the process in the middle of a package operation (SC-1 T6).</summary>
public class MainWindowCloseTests
{
    private readonly PackagesTabHarness _packages = new PackagesTabHarness().WithSource("App A");
    private readonly TaskCompletionSource<PackageFetchResult> _gate = new();

    [AvaloniaFact]
    public async Task Close_NoOperationRunning_ClosesAtOnce()
    {
        var (window, _) = await ShowAsync();
        var closed = false;
        window.Closed += (_, _) => closed = true;

        window.Close();

        closed.Should().BeTrue();
    }

    [AvaloniaFact]
    public async Task Close_WhileAnOperationRuns_KeepsTheWindowOpen()
    {
        var (window, main) = await ShowAsync();
        var closed = false;
        window.Closed += (_, _) => closed = true;
        var fetch = main.PackagesTab.Sources.Single().FetchCommand.ExecuteAsync(null);

        window.Close();

        closed.Should().BeFalse();
        await FinishAsync(fetch);
        window.Close();
        closed.Should().BeTrue();
    }

    [AvaloniaFact]
    public async Task CloseWhenFinished_ClosesTheWindowOnlyAfterTheOperationEnded()
    {
        var (window, main) = await ShowAsync();
        var closed = false;
        window.Closed += (_, _) => closed = true;
        var fetch = main.PackagesTab.Sources.Single().FetchCommand.ExecuteAsync(null);
        window.Close();
        main.IsCloseQuestionVisible.Should().BeTrue();
        Texts(window).Should().Contain([Strings.CloseWhileRunningQuestion, Strings.CloseWhenFinished, Strings.CloseKeepOpen]);

        main.CloseWhenFinishedCommand.Execute(null);
        window.Close();

        closed.Should().BeFalse();
        main.IsCloseQuestionVisible.Should().BeFalse("the user has answered already");
        Texts(window).Should().Contain(Strings.ClosePending);

        await FinishAsync(fetch);
        await Wait.UntilAsync(() => closed);
    }

    [AvaloniaFact]
    public async Task KeepOpen_TheWindowStaysAfterTheOperationEnded()
    {
        var (window, main) = await ShowAsync();
        var closed = false;
        window.Closed += (_, _) => closed = true;
        var fetch = main.PackagesTab.Sources.Single().FetchCommand.ExecuteAsync(null);
        window.Close();
        main.CloseWhenFinishedCommand.Execute(null);

        main.KeepOpenCommand.Execute(null);
        await FinishAsync(fetch);
        Dispatcher.UIThread.RunJobs();

        closed.Should().BeFalse();
        main.IsClosePending.Should().BeFalse();
        window.Close();
    }

    [AvaloniaFact]
    public async Task CloseWhenFinished_OperationEndedDuringTheQuestion_ClosesAtOnce()
    {
        var (window, main) = await ShowAsync();
        var closed = false;
        window.Closed += (_, _) => closed = true;
        var fetch = main.PackagesTab.Sources.Single().FetchCommand.ExecuteAsync(null);
        window.Close();
        await FinishAsync(fetch);
        closed.Should().BeFalse("the question has not been answered");

        main.CloseWhenFinishedCommand.Execute(null);

        await Wait.UntilAsync(() => closed);
    }

    private static List<string?> Texts(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
    }

    private Task FinishAsync(Task fetch)
    {
        _gate.SetResult(new PackageFetchResult(
            PackagesTabHarness.Report(PackageFetchCodes.Operation, "App A"), null, null, null));
        return fetch;
    }

    private async Task<(MainWindow Window, MainWindowViewModel Main)> ShowAsync()
    {
        _packages.Fetch.Setup(x => x.FetchAsync("App A", false, It.IsAny<IProgress<OperationProgress>>(), It.IsAny<CancellationToken>()))
            .Returns(_gate.Task);
        var settings = new Mock<ISettingsRepository>();
        settings.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var updates = new Mock<IUpdateService>();
        updates.Setup(x => x.GetCurrentVersion()).Returns("dev");
        var services = new Mock<ServicesTabViewModel>(
            Mock.Of<IServiceRepository>(), Mock.Of<IWindowsServiceManager>(), Mock.Of<IRestEndpointChecker>(),
            Mock.Of<IDockerContainerManager>(), settings.Object, Mock.Of<IClipboardService>(),
            Mock.Of<IMergedConfigurationService>(), Mock.Of<IDockerFeatureService>(), TimeProvider.System);
        var configuration = new Mock<ConfigurationTabViewModel>(
            Mock.Of<ILogFileRepository>(), Mock.Of<IFileSystemService>(), Mock.Of<IMergedConfigurationService>(),
            settings.Object, Mock.Of<IEnvironmentVariables>(), TimeProvider.System);
        var statistics = new Mock<StatisticsTabViewModel>(Mock.Of<IDockerStorageService>(), Mock.Of<IDockerFeatureService>(), TimeProvider.System);
        var main = new MainWindowViewModel(
            services.Object, configuration.Object, statistics.Object, await _packages.CreateAsync(), settings.Object, updates.Object,
            TimeProvider.System);

        // The headless test application lacks the resources of App.axaml that the window needs to load.
        Avalonia.Application.Current!.Resources["AccentBrush"] = Brushes.Blue;
        var window = new MainWindow { DataContext = main };
        // No theme in the headless test application: without one the window has no template.
        window.Styles.Add(new FluentTheme());
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, main);
    }
}
