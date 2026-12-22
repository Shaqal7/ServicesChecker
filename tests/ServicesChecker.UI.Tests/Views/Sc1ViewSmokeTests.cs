using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using FluentAssertions;
using Moq;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.UI.Tests.TestDoubles;
using ServicesChecker.UI.ViewModels;
using ServicesChecker.UI.Views;

namespace ServicesChecker.UI.Tests.Views;

/// <summary>The edited tab views load with their view models and react to the new properties (SC-1 T7).</summary>
public class Sc1ViewSmokeTests
{
    [AvaloniaFact]
    public async Task ConfigurationTabView_ProfilePathFieldIsDisabledWhenTheVariableIsSet()
    {
        var settings = new Mock<ISettingsRepository>();
        settings.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var logs = new Mock<ILogFileRepository>();
        logs.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<LogFileInfo>());
        var environment = new Mock<IEnvironmentVariables>();
        environment.Setup(x => x.Get(It.IsAny<string>())).Returns(@"D:\team.json");
        var viewModel = new ConfigurationTabViewModel(logs.Object, Mock.Of<IFileSystemService>(),
            new FakeMergedConfiguration(logFiles: logs.Object), settings.Object, environment.Object);
        await Wait.UntilAsync(() => !viewModel.IsBusy && !viewModel.IsProfilePathEditable);

        var window = new Window { Content = new ConfigurationTabView { DataContext = viewModel } };
        window.Show();

        var box = window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "ProfilePathBox");
        box.IsEnabled.Should().BeFalse();
        box.Text.Should().Be(@"D:\team.json");
        window.Close();
    }

    [AvaloniaFact]
    public async Task ConfigurationTabView_ShowsTheDeletionQuestionWithItsButtons()
    {
        var settings = new Mock<ISettingsRepository>();
        settings.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var logs = new Mock<ILogFileRepository>();
        logs.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LogFileInfo> { new() { FilePath = @"D:\Apps\AppA\app.log", FileName = "app.log" } });
        var files = new Mock<IFileSystemService>();
        files.Setup(x => x.FileExists(It.IsAny<string>())).Returns(true);
        var viewModel = new ConfigurationTabViewModel(logs.Object, files.Object,
            new FakeMergedConfiguration(logFiles: logs.Object), settings.Object, Mock.Of<IEnvironmentVariables>());
        await Wait.UntilAsync(() => !viewModel.IsBusy && viewModel.LogFiles.Count == 1);
        var view = new ConfigurationTabView { DataContext = viewModel };
        var window = new Window { Content = view };
        window.Show();
        var overlay = view.FindControl<Border>("DeletionConfirmationOverlay")!;
        overlay.IsVisible.Should().BeFalse();

        viewModel.DeleteAllFromDiskCommand.Execute(null);
        window.UpdateLayout();

        overlay.IsVisible.Should().BeTrue();
        overlay.GetVisualDescendants().OfType<Button>().Select(b => b.Command)
            .Should().Contain([viewModel.ConfirmDeletionCommand, viewModel.CancelDeletionCommand]);
        window.Close();
    }

    [AvaloniaFact]
    public async Task StatisticsTabView_LoadsWhenDockerIsHidden()
    {
        var feature = new Mock<IDockerFeatureService>();
        feature.Setup(x => x.GetStateAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DockerFeatureState(DockerMode.Disabled, false, null));
        var viewModel = new StatisticsTabViewModel(Mock.Of<IDockerStorageService>(), feature.Object);
        await viewModel.RefreshCommand.ExecuteAsync(null);

        var window = new Window { Content = new StatisticsTabView { DataContext = viewModel } };
        window.Show();

        window.GetVisualDescendants().OfType<TextBlock>().Should().Contain(t => t.Text != null && t.Text.Contains("hidden"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task ServicesTabView_LoadsWithAProfileServiceAndHiddenDocker()
    {
        var services = new Mock<IServiceRepository>();
        services.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<ServiceInfo>());
        var merged = new FakeMergedConfiguration(services.Object);
        merged.ProfileServices.Add(new ServiceInfo { Name = "App A" });
        var feature = new Mock<IDockerFeatureService>();
        feature.Setup(x => x.GetStateAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DockerFeatureState(DockerMode.Disabled, false, null));
        var settings = new Mock<ISettingsRepository>();
        settings.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var viewModel = new ServicesTabViewModel(services.Object, Mock.Of<IWindowsServiceManager>(),
            Mock.Of<IRestEndpointChecker>(), Mock.Of<IDockerContainerManager>(), settings.Object,
            Mock.Of<IClipboardService>(), merged, feature.Object);
        await Wait.UntilAsync(() => !viewModel.IsBusy && viewModel.Services.Count == 1);

        var window = new Window { Content = new ServicesTabView { DataContext = viewModel } };
        window.Show();

        window.GetVisualDescendants().OfType<DataGrid>().Should().ContainSingle();
        window.Close();
    }
}
