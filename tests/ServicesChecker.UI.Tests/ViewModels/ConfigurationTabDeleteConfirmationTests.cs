using FluentAssertions;
using Moq;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.UI.Tests.TestDoubles;
using ServicesChecker.UI.ViewModels;

namespace ServicesChecker.UI.Tests.ViewModels;

/// <summary>Deleting log files from disk must not happen on one click (SC-1 T9 F1).</summary>
public class ConfigurationTabDeleteConfirmationTests
{
    private const string LocalPath = @"C:\Logs\local.log";
    private const string ProfilePath = @"D:\Apps\AppA\profile.log";

    private readonly Mock<IFileSystemService> _fileSystem = new();
    private readonly Mock<ILogFileRepository> _logFileRepository = new();
    private readonly FakeMergedConfiguration _merged;

    public ConfigurationTabDeleteConfirmationTests()
    {
        _logFileRepository.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LogFileInfo> { new() { FilePath = LocalPath, FileName = "local.log" } });
        _fileSystem.Setup(x => x.FileExists(It.IsAny<string>())).Returns(true);
        _merged = new FakeMergedConfiguration(logFiles: _logFileRepository.Object);
        _merged.ProfileLogFiles.Add(new LogFileInfo { FilePath = ProfilePath, FileName = "profile.log" });
    }

    [Fact]
    public async Task DeleteAllFromDisk_BeforeTheUserConfirms_DeletesNothing()
    {
        var viewModel = await CreateViewModelAsync();

        viewModel.DeleteAllFromDiskCommand.Execute(null);

        VerifyDeleted(Times.Never());
    }

    [Fact]
    public async Task DeleteFromDisk_ProfileItemBeforeTheUserConfirms_DeletesNothing()
    {
        var viewModel = await CreateViewModelAsync();

        await viewModel.DeleteFromDiskCommand.ExecuteAsync(viewModel.LogFiles.Single(l => l.IsFromProfile));

        VerifyDeleted(Times.Never());
    }

    [Fact]
    public async Task DeleteAllFromDisk_Question_NamesEveryFileAndMarksProfileItems()
    {
        var viewModel = await CreateViewModelAsync();

        viewModel.DeleteAllFromDiskCommand.Execute(null);

        var confirmation = viewModel.DeletionConfirmation!;
        confirmation.Title.Should().Contain("(2)");
        confirmation.ProfileText.Should().Contain("team profile: 1.");
        confirmation.Lines.Should().BeEquivalentTo(LocalPath, $"{ProfilePath} (from the team profile)");
    }

    [Fact]
    public async Task DeleteAllFromDisk_Cancelled_DeletesNothing()
    {
        var viewModel = await CreateViewModelAsync();
        viewModel.DeleteAllFromDiskCommand.Execute(null);

        viewModel.CancelDeletionCommand.Execute(null);
        await viewModel.ConfirmDeletionCommand.ExecuteAsync(null);

        viewModel.DeletionConfirmation.Should().BeNull();
        VerifyDeleted(Times.Never());
    }

    [Fact]
    public async Task DeleteAllFromDisk_Confirmed_DeletesExactlyTheListedFiles()
    {
        var viewModel = await CreateViewModelAsync();
        viewModel.DeleteAllFromDiskCommand.Execute(null);
        // The profile gains a file while the question is on screen.
        _merged.ProfileLogFiles.Add(new LogFileInfo { FilePath = @"D:\Apps\AppA\later.log", FileName = "later.log" });
        await viewModel.LoadLogFilesCommand.ExecuteAsync(null);

        await viewModel.ConfirmDeletionCommand.ExecuteAsync(null);

        viewModel.DeletionConfirmation.Should().BeNull();
        VerifyDeleted(Times.Exactly(2));
        _fileSystem.Verify(x => x.DeleteFileAsync(LocalPath, It.IsAny<CancellationToken>()), Times.Once);
        _fileSystem.Verify(x => x.DeleteFileAsync(ProfilePath, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DeleteFromDisk_ProfileItemConfirmed_DeletesThatFile()
    {
        var viewModel = await CreateViewModelAsync();
        await viewModel.DeleteFromDiskCommand.ExecuteAsync(viewModel.LogFiles.Single(l => l.IsFromProfile));
        viewModel.DeletionConfirmation!.Lines.Should().Equal($"{ProfilePath} (from the team profile)");

        await viewModel.ConfirmDeletionCommand.ExecuteAsync(null);

        VerifyDeleted(Times.Once());
        _fileSystem.Verify(x => x.DeleteFileAsync(ProfilePath, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DeleteFromDisk_ProfilePathWithBidiCharactersAndDotDot_ShowsTheResolvedPathWithVisibleControls()
    {
        // Displayed raw, the right-to-left override makes the end of the line read "...\..\..\app.log".
        const string crafted = "D:\\Apps\\AppA\\logs\\x\u202Egol.ppa\\..\\..\\victim.db";
        _merged.ProfileLogFiles.Clear();
        _merged.ProfileLogFiles.Add(new LogFileInfo { FilePath = crafted, FileName = "app.log" });
        var viewModel = await CreateViewModelAsync();

        await viewModel.DeleteFromDiskCommand.ExecuteAsync(viewModel.LogFiles.Single(l => l.IsFromProfile));

        viewModel.DeletionConfirmation!.Lines.Should().Equal(@"D:\Apps\AppA\victim.db (from the team profile)");
    }

    [Fact]
    public async Task DeleteAllFromDisk_PathWithFormatCharacters_ShowsThemAsCodePoints()
    {
        _merged.ProfileLogFiles.Clear();
        _merged.ProfileLogFiles.Add(new LogFileInfo { FilePath = "D:\\Logs\\a\u202E\u200Bb.log", FileName = "b.log" });
        var viewModel = await CreateViewModelAsync();

        viewModel.DeleteAllFromDiskCommand.Execute(null);

        viewModel.DeletionConfirmation!.Lines.Should().Contain(@"D:\Logs\a[U+202E][U+200B]b.log (from the team profile)");
    }

    [Fact]
    public async Task DeleteFromDisk_LocalItem_DeletesWithoutAQuestion()
    {
        var viewModel = await CreateViewModelAsync();

        await viewModel.DeleteFromDiskCommand.ExecuteAsync(viewModel.LogFiles.Single(l => !l.IsFromProfile));

        viewModel.DeletionConfirmation.Should().BeNull();
        _fileSystem.Verify(x => x.DeleteFileAsync(LocalPath, It.IsAny<CancellationToken>()), Times.Once);
    }

    private void VerifyDeleted(Times times) =>
        _fileSystem.Verify(x => x.DeleteFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), times);

    private async Task<ConfigurationTabViewModel> CreateViewModelAsync()
    {
        var settings = new Mock<ISettingsRepository>();
        settings.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var viewModel = new ConfigurationTabViewModel(_logFileRepository.Object, _fileSystem.Object, _merged,
            settings.Object, Mock.Of<IEnvironmentVariables>());
        await Wait.UntilAsync(() => !viewModel.IsBusy && viewModel.LogFiles.Count == 2);
        return viewModel;
    }
}
