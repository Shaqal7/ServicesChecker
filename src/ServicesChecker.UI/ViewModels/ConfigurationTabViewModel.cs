using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;
using ServicesChecker.UI.Resources;

namespace ServicesChecker.UI.ViewModels;

public partial class ConfigurationTabViewModel : ViewModelBase
{
    private readonly ILogFileRepository _logFileRepository;
    private readonly IFileSystemService _fileSystemService;
    private readonly IMergedConfigurationService _mergedConfiguration;
    private readonly ISettingsRepository _settingsRepository;
    private readonly IEnvironmentVariables _environment;
    private readonly TimeProvider _timeProvider;
    private CancellationTokenSource? _refreshCts;

    [ObservableProperty]
    private ObservableCollection<LogFileItemViewModel> _logFiles = [];

    [ObservableProperty]
    private LogFileItemViewModel? _selectedLogFile;

    [ObservableProperty]
    private string _profilePathInput = string.Empty;

    [ObservableProperty]
    private string _packagesRootInput = string.Empty;

    /// <summary>False while the profile path comes from the environment variable (the field is disabled).</summary>
    [ObservableProperty]
    private bool _isProfilePathEditable = true;

    /// <summary>Explains why the profile path field is disabled; null while it is editable.</summary>
    [ObservableProperty]
    private string? _profilePathNote;

    [ObservableProperty]
    private string _profileStatusText = string.Empty;

    [ObservableProperty]
    private ObservableCollection<string> _configurationProblems = [];

    /// <summary>Confirmation after a successful save of the settings; null otherwise.</summary>
    [ObservableProperty]
    private string? _settingsInfo;

    [ObservableProperty]
    private DockerModeOption _selectedDockerModeOption;

    /// <summary>The deletion from disk waiting for the user's confirmation; null when there is none.</summary>
    [ObservableProperty]
    private LogFileDeletionConfirmation? _deletionConfirmation;

    public IReadOnlyList<DockerModeOption> DockerModeOptions { get; } =
    [
        new(DockerMode.Auto, Strings.DockerModeAuto),
        new(DockerMode.Enabled, Strings.DockerModeEnabled),
        new(DockerMode.Disabled, Strings.DockerModeDisabled)
    ];

    public DockerMode SelectedDockerMode
    {
        get => SelectedDockerModeOption.Mode;
        set => SelectedDockerModeOption = DockerModeOptions.First(o => o.Mode == value);
    }

    /// <summary>Raised after the settings or the profile changed, so other tabs reload (Docker mode, profile items).</summary>
    public event EventHandler? ConfigurationChanged;

    public ConfigurationTabViewModel(
        ILogFileRepository logFileRepository,
        IFileSystemService fileSystemService,
        IMergedConfigurationService mergedConfiguration,
        ISettingsRepository settingsRepository,
        IEnvironmentVariables environment,
        TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logFileRepository = logFileRepository;
        _fileSystemService = fileSystemService;
        _mergedConfiguration = mergedConfiguration;
        _settingsRepository = settingsRepository;
        _environment = environment;
        _selectedDockerModeOption = DockerModeOptions[0];

        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        await LoadSettingsAsync();
        await LoadLogFilesAsync();
    }

    partial void OnSelectedDockerModeOptionChanged(DockerModeOption value) => OnPropertyChanged(nameof(SelectedDockerMode));

    private async Task LoadSettingsAsync()
    {
        var variable = _environment.Get(ConfigurationFiles.ProfileEnvironmentVariable);
        var fromVariable = !string.IsNullOrWhiteSpace(variable);
        IsProfilePathEditable = !fromVariable;
        ProfilePathNote = fromVariable
            ? string.Format(CultureInfo.CurrentCulture, Strings.ConfigProfilePathFromVariable, ConfigurationFiles.ProfileEnvironmentVariable)
            : null;

        try
        {
            var settings = await _settingsRepository.GetAsync();
            ProfilePathInput = fromVariable ? variable!.Trim() : settings.ProfilePath ?? string.Empty;
            PackagesRootInput = settings.PackagesRoot ?? string.Empty;
            SelectedDockerMode = settings.DockerMode;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (fromVariable)
                ProfilePathInput = variable!.Trim();
            SetError(string.Format(CultureInfo.CurrentCulture, Strings.SettingsLoadFailed, ex.Message));
        }
    }

    /// <summary>
    /// Saves the profile path, the working folder and the Docker mode. A relative path is refused and nothing is
    /// written. Only these three fields change; the rest of <c>settings.json</c> is kept as read.
    /// </summary>
    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        SettingsInfo = null;
        var profilePath = ProfilePathInput.Trim();
        var packagesRoot = PackagesRootInput.Trim();

        if (IsProfilePathEditable && profilePath.Length > 0 && !Path.IsPathFullyQualified(profilePath))
        {
            SetError(Strings.ProfilePathMustBeAbsolute);
            return;
        }

        if (packagesRoot.Length > 0 && !Path.IsPathFullyQualified(packagesRoot))
        {
            SetError(Strings.PackagesRootMustBeAbsolute);
            return;
        }

        try
        {
            ClearError();
            var settings = await _settingsRepository.GetAsync();
            if (IsProfilePathEditable)
                settings.ProfilePath = profilePath.Length == 0 ? null : profilePath;
            settings.PackagesRoot = packagesRoot.Length == 0 ? null : packagesRoot;
            settings.DockerMode = SelectedDockerMode;
            await _settingsRepository.SaveAsync(settings);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            SetError(string.Format(CultureInfo.CurrentCulture, Strings.SettingsSaveFailed, ex.Message));
            return;
        }

        await LoadConfigurationAsync(refreshProfile: true);
        SettingsInfo = Strings.SettingsSaved;
        ConfigurationChanged?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task RefreshProfileAsync()
    {
        await LoadConfigurationAsync(refreshProfile: true);
        ConfigurationChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowProfileState(MergedConfiguration merged)
    {
        var profile = merged.Profile;
        ProfileStatusText = profile.State switch
        {
            ProfileState.Loaded => string.Format(CultureInfo.CurrentCulture, Strings.ProfileStateLoaded, profile.Path),
            ProfileState.Cached => string.Format(CultureInfo.CurrentCulture, Strings.ProfileStateCached,
                profile.Reason, FormatTime(profile.CachedAtUtc)),
            ProfileState.Unavailable => string.Format(CultureInfo.CurrentCulture, Strings.ProfileStateUnavailable, profile.Reason),
            _ => profile.Reason is { Length: > 0 }
                ? string.Format(CultureInfo.CurrentCulture, Strings.ProfileStateUnavailable, profile.Reason)
                : Strings.ProfileStateNone
        };

        ConfigurationProblems = new ObservableCollection<string>(merged.Problems.Select(p =>
            string.Format(CultureInfo.CurrentCulture, Strings.ConfigProblemFormat, p.File, p.Entry, p.Reason)));
    }

    private static string FormatTime(DateTime? utc) =>
        utc is null ? "?" : utc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    [RelayCommand]
    private Task LoadLogFilesAsync() => LoadConfigurationAsync(refreshProfile: false);

    private async Task LoadConfigurationAsync(bool refreshProfile)
    {
        try
        {
            IsBusy = true;
            ClearError();

            var merged = await _mergedConfiguration.GetAsync(refreshProfile);
            var viewModels = new List<LogFileItemViewModel>();

            foreach (var item in merged.LogFiles)
            {
                // The entity may be shared with the cached profile: fill the status on the view model only.
                var viewModel = LogFileItemViewModel.FromEntity(item.Item, item.Origin);
                viewModel.Exists = _fileSystemService.FileExists(viewModel.FilePath);
                if (viewModel.Exists)
                {
                    viewModel.FileSizeBytes = _fileSystemService.GetFileSize(viewModel.FilePath);
                    viewModel.LastModified = _fileSystemService.GetLastModified(viewModel.FilePath);
                }

                viewModels.Add(viewModel);
            }

            LogFiles = new ObservableCollection<LogFileItemViewModel>(viewModels);
            ShowProfileState(merged);
        }
        catch (Exception ex)
        {
            SetError($"Failed to load log files: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task AddLogFileAsync(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return;

        try
        {
            var logFile = new LogFileInfo
            {
                FilePath = filePath,
                FileName = Path.GetFileName(filePath),
                Exists = _fileSystemService.FileExists(filePath)
            };

            if (logFile.Exists)
            {
                logFile.FileSizeBytes = _fileSystemService.GetFileSize(filePath);
                logFile.LastModified = _fileSystemService.GetLastModified(filePath);
            }

            await _logFileRepository.AddAsync(logFile);
            AddToList(logFile);
        }
        catch (Exception ex)
        {
            SetError($"Failed to add log file: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task AddMultipleLogFilesAsync(IEnumerable<string>? filePaths)
    {
        if (filePaths == null || !filePaths.Any())
            return;

        try
        {
            IsBusy = true;
            ClearError();

            // Get current log files
            var currentLogFiles = await _logFileRepository.GetAllAsync();
            var logFilesList = currentLogFiles.ToList();

            // Create new log file entities
            var newLogFiles = new List<LogFileInfo>();
            foreach (var filePath in filePaths)
            {
                if (string.IsNullOrWhiteSpace(filePath))
                    continue;

                // Skip if already exists in repository
                if (logFilesList.Any(lf => lf.FilePath.Equals(filePath, StringComparison.OrdinalIgnoreCase)))
                    continue;

                var logFile = new LogFileInfo
                {
                    FilePath = filePath,
                    FileName = Path.GetFileName(filePath),
                    Exists = _fileSystemService.FileExists(filePath)
                };

                if (logFile.Exists)
                {
                    logFile.FileSizeBytes = _fileSystemService.GetFileSize(filePath);
                    logFile.LastModified = _fileSystemService.GetLastModified(filePath);
                }

                newLogFiles.Add(logFile);
                logFilesList.Add(logFile);
            }

            // Save all at once (more efficient than multiple AddAsync calls)
            if (newLogFiles.Count > 0)
            {
                await _logFileRepository.SaveAllAsync(logFilesList);

                // Add to UI collection
                foreach (var logFile in newLogFiles)
                {
                    AddToList(logFile);
                }
            }
        }
        catch (Exception ex)
        {
            SetError($"Failed to add log files: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RemoveLogFileAsync(LogFileItemViewModel? logFile)
    {
        if (logFile == null) return;

        if (logFile.IsFromProfile)
        {
            SetError(string.Format(CultureInfo.CurrentCulture, Strings.ProfileItemReadOnly, logFile.FileName));
            return;
        }

        try
        {
            await _logFileRepository.RemoveAsync(logFile.FilePath);
            if (logFile.Origin == ItemOrigin.LocalOverride)
            {
                // The profile item of the same path shows again.
                await LoadLogFilesAsync();
                return;
            }

            LogFiles.Remove(logFile);
        }
        catch (Exception ex)
        {
            SetError($"Failed to remove log file: {ex.Message}");
        }
    }

    /// <summary>Adds a newly saved local item; it replaces the profile item with the same path (shown as an override).</summary>
    private void AddToList(LogFileInfo logFile)
    {
        var replaced = LogFiles.FirstOrDefault(l => l.IsFromProfile
            && l.FilePath.Equals(logFile.FilePath, StringComparison.OrdinalIgnoreCase));
        if (replaced is not null)
            LogFiles.Remove(replaced);

        LogFiles.Add(LogFileItemViewModel.FromEntity(
            logFile, replaced is not null ? ItemOrigin.LocalOverride : ItemOrigin.Local));
    }

    /// <summary>Asks before deleting every existing file of the list; see <see cref="ConfirmDeletionAsync"/>.</summary>
    [RelayCommand]
    private void DeleteAllFromDisk()
    {
        var existing = LogFiles.Where(lf => lf.Exists).ToList();
        if (existing.Count > 0)
            DeletionConfirmation = new LogFileDeletionConfirmation(existing, deleteAll: true);
    }

    /// <summary>
    /// Deletes a local log file at once. A file listed by the team profile is deleted only after a confirmation,
    /// because the user did not choose its path.
    /// </summary>
    [RelayCommand]
    private async Task DeleteFromDiskAsync(LogFileItemViewModel? logFile)
    {
        if (logFile == null || !logFile.Exists) return;

        if (logFile.IsFromProfile)
        {
            DeletionConfirmation = new LogFileDeletionConfirmation([logFile], deleteAll: false);
            return;
        }

        await DeleteFilesAsync([logFile.FilePath], "Failed to delete file");
    }

    [RelayCommand]
    private async Task ConfirmDeletionAsync()
    {
        var confirmed = DeletionConfirmation;
        DeletionConfirmation = null;
        if (confirmed is null) return;

        // Exactly the listed files, even if the list was reloaded while the question was on screen.
        await DeleteFilesAsync(confirmed.FilePaths,
            confirmed.DeleteAll ? "Failed to delete all log files" : "Failed to delete file");
    }

    [RelayCommand]
    private void CancelDeletion() => DeletionConfirmation = null;

    private async Task DeleteFilesAsync(IReadOnlyList<string> filePaths, string failure)
    {
        try
        {
            IsBusy = true;
            ClearError();

            foreach (var filePath in filePaths)
            {
                await _fileSystemService.DeleteFileAsync(filePath);
            }

            // Refresh the list to update status
            await LoadLogFilesAsync();
        }
        catch (Exception ex)
        {
            SetError($"{failure}: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadLogFilesAsync();
    }

    /// <summary>The loop started by the last <see cref="StartAutoRefresh"/>.</summary>
    internal Task AutoRefreshTask { get; private set; } = Task.CompletedTask;

    public virtual void StartAutoRefresh()
    {
        // At most one loop is live: a second Start replaces the first.
        StopAutoRefresh();
        _refreshCts = new CancellationTokenSource();

        // The loop keeps its own token: the field is cleared or replaced while a refresh is still running.
        var token = _refreshCts.Token;
        AutoRefreshTask = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                await LoadLogFilesAsync();

                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(10000), _timeProvider, token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        });
    }

    public virtual void StopAutoRefresh()
    {
        _refreshCts?.Cancel();
        _refreshCts?.Dispose();
        _refreshCts = null;
    }
}

/// <summary>An entry of the Docker mode selector: the mode and its display text.</summary>
public sealed record DockerModeOption(DockerMode Mode, string Label)
{
    public override string ToString() => Label;
}
