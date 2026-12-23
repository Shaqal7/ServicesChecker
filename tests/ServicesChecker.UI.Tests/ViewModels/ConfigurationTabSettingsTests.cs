using FluentAssertions;
using Moq;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;
using ServicesChecker.UI.Resources;
using ServicesChecker.UI.Tests.TestDoubles;
using ServicesChecker.UI.ViewModels;

namespace ServicesChecker.UI.Tests.ViewModels;

/// <summary>Settings, profile state and profile-marked items of the Configuration tab (SC-1 T7).</summary>
public class ConfigurationTabSettingsTests
{
    private const string ProfileLog = @"D:\Logs\profile.log";

    private readonly Mock<ILogFileRepository> _logFiles = new();
    private readonly Mock<ISettingsRepository> _settingsRepository = new();
    private readonly Mock<IEnvironmentVariables> _environment = new();
    private readonly Mock<IFileSystemService> _fileSystem = new();
    private readonly FakeMergedConfiguration _merged;
    private readonly List<LogFileInfo> _localLogs = [];
    private readonly AppSettings _settings = new() { Theme = ThemeMode.Light };

    public ConfigurationTabSettingsTests()
    {
        _logFiles.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _localLogs.ToList());
        _logFiles.Setup(x => x.RemoveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, CancellationToken>((path, _) => _localLogs.RemoveAll(l => l.FilePath == path))
            .Returns(Task.CompletedTask);
        _settingsRepository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _settings);
        _merged = new FakeMergedConfiguration(logFiles: _logFiles.Object);
    }

    private async Task<ConfigurationTabViewModel> CreateAsync()
    {
        var viewModel = new ConfigurationTabViewModel(
            _logFiles.Object, _fileSystem.Object, _merged, _settingsRepository.Object, _environment.Object);
        await Wait.UntilAsync(() => !viewModel.IsBusy && _merged.RefreshRequests.Count > 0);
        return viewModel;
    }

    [Fact]
    public async Task SaveSettings_ValidInput_PersistsProfilePathPackagesRootAndDockerMode()
    {
        var viewModel = await CreateAsync();
        viewModel.ProfilePathInput = @"\\server\profiles\team.json";
        viewModel.PackagesRootInput = @"D:\Packages";
        viewModel.SelectedDockerMode = DockerMode.Disabled;
        AppSettings? saved = null;
        _settingsRepository.Setup(x => x.SaveAsync(It.IsAny<AppSettings>(), It.IsAny<CancellationToken>()))
            .Callback<AppSettings, CancellationToken>((s, _) => saved = s).Returns(Task.CompletedTask);

        await viewModel.SaveSettingsCommand.ExecuteAsync(null);

        saved.Should().NotBeNull();
        saved!.ProfilePath.Should().Be(@"\\server\profiles\team.json");
        saved.PackagesRoot.Should().Be(@"D:\Packages");
        saved.DockerMode.Should().Be(DockerMode.Disabled);
        saved.Theme.Should().Be(ThemeMode.Light, "the other settings are kept");
        viewModel.ErrorMessage.Should().BeNull();
        viewModel.SettingsInfo.Should().Be(Strings.SettingsSaved);
    }

    [Fact]
    public async Task SaveSettings_EmptyFields_ClearTheStoredPaths()
    {
        _settings.ProfilePath = @"D:\old.json";
        _settings.PackagesRoot = @"D:\old";
        var viewModel = await CreateAsync();
        await Wait.UntilAsync(() => viewModel.ProfilePathInput == @"D:\old.json");
        viewModel.ProfilePathInput = "  ";
        viewModel.PackagesRootInput = "";

        await viewModel.SaveSettingsCommand.ExecuteAsync(null);

        _settingsRepository.Verify(x => x.SaveAsync(
            It.Is<AppSettings>(s => s.ProfilePath == null && s.PackagesRoot == null), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(@"profiles\team.json", @"D:\Packages")]
    [InlineData(@"\\server\profiles\team.json", @"packages")]
    public async Task SaveSettings_RelativePath_ShowsMessageAndSavesNothing(string profilePath, string packagesRoot)
    {
        var viewModel = await CreateAsync();
        viewModel.ProfilePathInput = profilePath;
        viewModel.PackagesRootInput = packagesRoot;
        var raised = false;
        viewModel.ConfigurationChanged += (_, _) => raised = true;

        await viewModel.SaveSettingsCommand.ExecuteAsync(null);

        viewModel.ErrorMessage.Should().Be(profilePath.StartsWith("profiles")
            ? Strings.ProfilePathMustBeAbsolute
            : Strings.PackagesRootMustBeAbsolute);
        _settingsRepository.Verify(x => x.SaveAsync(It.IsAny<AppSettings>(), It.IsAny<CancellationToken>()), Times.Never);
        raised.Should().BeFalse();
    }

    [Fact]
    public async Task SaveSettings_SettingsFileUnreadable_DoesNotOverwriteIt()
    {
        var viewModel = await CreateAsync();
        _settingsRepository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new System.Text.Json.JsonException("corrupt"));
        viewModel.PackagesRootInput = @"D:\Packages";

        await viewModel.SaveSettingsCommand.ExecuteAsync(null);

        viewModel.ErrorMessage.Should().Contain("corrupt");
        _settingsRepository.Verify(x => x.SaveAsync(It.IsAny<AppSettings>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SaveSettings_Saved_RaisesConfigurationChangedSoOtherTabsReload()
    {
        var viewModel = await CreateAsync();
        var raised = 0;
        viewModel.ConfigurationChanged += (_, _) => raised++;
        _merged.RefreshRequests.Clear();

        viewModel.SelectedDockerMode = DockerMode.Enabled;
        await viewModel.SaveSettingsCommand.ExecuteAsync(null);

        raised.Should().Be(1);
        _merged.RefreshRequests.Should().Contain(true, "the profile is read again after a save");
    }

    [Fact]
    public async Task Settings_ProfileVariableSet_DisablesTheFieldShowsTheVariablePathAndKeepsTheStoredOne()
    {
        _environment.Setup(x => x.Get(ConfigurationFiles.ProfileEnvironmentVariable)).Returns(@"\\server\env\team.json");
        _settings.ProfilePath = @"D:\stored.json";

        var viewModel = await CreateAsync();
        await Wait.UntilAsync(() => viewModel.ProfilePathInput != string.Empty);

        viewModel.IsProfilePathEditable.Should().BeFalse();
        viewModel.ProfilePathInput.Should().Be(@"\\server\env\team.json");
        viewModel.ProfilePathNote.Should().Contain(ConfigurationFiles.ProfileEnvironmentVariable);

        await viewModel.SaveSettingsCommand.ExecuteAsync(null);

        _settingsRepository.Verify(x => x.SaveAsync(
            It.Is<AppSettings>(s => s.ProfilePath == @"D:\stored.json"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Settings_NoVariable_FieldIsEditableAndShowsTheStoredPath()
    {
        _settings.ProfilePath = @"D:\stored.json";
        _settings.DockerMode = DockerMode.Enabled;

        var viewModel = await CreateAsync();
        await Wait.UntilAsync(() => viewModel.ProfilePathInput == @"D:\stored.json");

        viewModel.IsProfilePathEditable.Should().BeTrue();
        viewModel.ProfilePathNote.Should().BeNull();
        viewModel.SelectedDockerMode.Should().Be(DockerMode.Enabled);
    }

    [Fact]
    public async Task ProfileStatus_Cached_ShowsTheTimeOfTheCopy()
    {
        _merged.Profile = new ProfileLoadResult
        {
            State = ProfileState.Cached,
            Reason = "share not reachable",
            CachedAtUtc = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc)
        };

        var viewModel = await CreateAsync();

        viewModel.ProfileStatusText.Should().Contain("share not reachable").And.Contain("2026-12-16");
    }

    [Fact]
    public async Task ProfileStatus_Unavailable_ShowsTheReason()
    {
        _merged.Profile = new ProfileLoadResult { State = ProfileState.Unavailable, Reason = "file not found" };

        var viewModel = await CreateAsync();

        viewModel.ProfileStatusText.Should().Contain("file not found");
    }

    [Fact]
    public async Task ProfileStatus_LoadedAndNone_ShowThePathOrNoProfile()
    {
        _merged.Profile = new ProfileLoadResult { State = ProfileState.Loaded, Path = @"D:\team.json" };
        var loaded = await CreateAsync();
        loaded.ProfileStatusText.Should().Contain(@"D:\team.json");

        _merged.Profile = new ProfileLoadResult { State = ProfileState.None };
        var none = await CreateAsync();
        none.ProfileStatusText.Should().Be(Strings.ProfileStateNone);
    }

    [Fact]
    public async Task ConfigurationProblems_AreListedWithFileEntryAndReason()
    {
        _merged.Problems.Add(new ConfigProblem("logfiles.json", "filePath \"x\"", "not an absolute path"));

        var viewModel = await CreateAsync();

        viewModel.ConfigurationProblems.Should().ContainSingle()
            .Which.Should().Contain("logfiles.json").And.Contain("filePath \"x\"").And.Contain("not an absolute path");
    }

    [Fact]
    public async Task RefreshProfile_ReloadsTheProfileAndRaisesTheChangeEvent()
    {
        var viewModel = await CreateAsync();
        var raised = 0;
        viewModel.ConfigurationChanged += (_, _) => raised++;
        _merged.RefreshRequests.Clear();
        _merged.Profile = new ProfileLoadResult { State = ProfileState.Loaded, Path = @"D:\new.json" };

        await viewModel.RefreshProfileCommand.ExecuteAsync(null);

        _merged.RefreshRequests.Should().ContainSingle().Which.Should().BeTrue();
        viewModel.ProfileStatusText.Should().Contain(@"D:\new.json");
        raised.Should().Be(1);
    }

    [Fact]
    public async Task ProfileLogFile_IsMarkedAndCannotBeRemoved()
    {
        _merged.ProfileLogFiles.Add(new LogFileInfo { FilePath = ProfileLog, FileName = "profile.log" });
        var viewModel = await CreateAsync();
        var item = viewModel.LogFiles.Single();
        item.Origin.Should().Be(ItemOrigin.Profile);
        item.OriginText.Should().Be(Strings.OriginProfile);

        await viewModel.RemoveLogFileCommand.ExecuteAsync(item);

        _logFiles.Verify(x => x.RemoveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        viewModel.LogFiles.Should().ContainSingle();
        viewModel.ErrorMessage.Should().Contain("profile.log");
    }

    [Fact]
    public async Task LocalLogFileWithTheSamePath_IsShownAsAnOverrideAndCanBeRemoved()
    {
        _merged.ProfileLogFiles.Add(new LogFileInfo { FilePath = ProfileLog, FileName = "profile.log" });
        _localLogs.Add(new LogFileInfo { FilePath = ProfileLog, FileName = "profile.log" });
        var viewModel = await CreateAsync();
        var item = viewModel.LogFiles.Single();
        item.Origin.Should().Be(ItemOrigin.LocalOverride);
        item.OriginText.Should().Be(Strings.OriginLocalOverride);

        await viewModel.RemoveLogFileCommand.ExecuteAsync(item);

        viewModel.LogFiles.Should().ContainSingle().Which.Origin.Should().Be(ItemOrigin.Profile, "the profile item shows again");
    }

    [Fact]
    public async Task AddLogFile_WithThePathOfAProfileItem_BecomesAnOverride()
    {
        _merged.ProfileLogFiles.Add(new LogFileInfo { FilePath = ProfileLog, FileName = "profile.log" });
        var viewModel = await CreateAsync();

        await viewModel.AddMultipleLogFilesCommand.ExecuteAsync(new[] { ProfileLog });

        viewModel.LogFiles.Should().ContainSingle().Which.Origin.Should().Be(ItemOrigin.LocalOverride);
    }

    [Fact]
    public async Task AddLogFiles_SavedLocalListDoesNotContainProfileItems()
    {
        _merged.ProfileLogFiles.Add(new LogFileInfo { FilePath = ProfileLog, FileName = "profile.log" });
        _localLogs.Add(new LogFileInfo { FilePath = @"D:\Logs\local.log", FileName = "local.log" });
        var viewModel = await CreateAsync();
        List<LogFileInfo>? saved = null;
        _logFiles.Setup(x => x.SaveAllAsync(It.IsAny<IEnumerable<LogFileInfo>>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<LogFileInfo>, CancellationToken>((l, _) => saved = l.ToList()).Returns(Task.CompletedTask);

        await viewModel.AddMultipleLogFilesCommand.ExecuteAsync(new[] { @"D:\Logs\new.log" });

        saved.Should().NotBeNull();
        saved!.Select(l => l.FilePath).Should().BeEquivalentTo(@"D:\Logs\local.log", @"D:\Logs\new.log");
    }

    [Fact]
    public async Task LoadingLogFiles_DoesNotChangeTheSharedProfileEntity()
    {
        var shared = new LogFileInfo { FilePath = ProfileLog, FileName = "profile.log" };
        _merged.ProfileLogFiles.Add(shared);
        _fileSystem.Setup(x => x.FileExists(ProfileLog)).Returns(true);
        _fileSystem.Setup(x => x.GetFileSize(ProfileLog)).Returns(1234);

        var viewModel = await CreateAsync();

        viewModel.LogFiles.Single().FileSizeBytes.Should().Be(1234);
        shared.FileSizeBytes.Should().Be(0);
        shared.Exists.Should().BeFalse();
    }
}
