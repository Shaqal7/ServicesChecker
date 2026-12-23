using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.UI.Resources;

namespace ServicesChecker.UI.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    /// <summary>Position of the Packages tab in <c>MainWindow.axaml</c>.</summary>
    public const int PackagesTabIndex = 3;

    // GitHub allows 60 unauthenticated requests per hour per IP address, and every computer behind that address
    // shares them.
    private static readonly TimeSpan UpdateCheckInterval = TimeSpan.FromHours(4);

    private readonly ISettingsRepository _settingsRepository;
    private readonly IUpdateService _updateService;
    private readonly PeriodicTimer _updateCheckTimer;

    [ObservableProperty]
    private ServicesTabViewModel _servicesTab;

    [ObservableProperty]
    private ConfigurationTabViewModel _configurationTab;

    [ObservableProperty]
    private StatisticsTabViewModel _statisticsTab;

    [ObservableProperty]
    private PackagesTabViewModel _packagesTab;

    [ObservableProperty]
    private int _selectedTabIndex;

    [ObservableProperty]
    private ThemeMode _currentTheme = ThemeMode.Dark;

    [ObservableProperty]
    private bool _isUpdateAvailable;

    [ObservableProperty]
    private UpdateInfo? _availableUpdate;

    [ObservableProperty]
    private bool _isDownloadingUpdate;

    [ObservableProperty]
    private double _downloadProgress;

    [ObservableProperty]
    private string? _updateStatusMessage;

    /// <summary>
    /// Why the last requested update did not start; shown in the window until the next attempt. Kept apart from
    /// <see cref="UpdateStatusMessage"/>, which the periodic update check overwrites.
    /// </summary>
    [ObservableProperty]
    private string? _updateBlockedMessage;

    /// <summary>The window was asked to close during an operation and the user has not answered yet.</summary>
    [ObservableProperty]
    private bool _isCloseQuestionVisible;

    /// <summary>The user chose to close; the window waits for the running operation.</summary>
    [ObservableProperty]
    private bool _isClosePending;

    public string CurrentVersion => _updateService.GetCurrentVersion();

    /// <summary>
    /// Whether ending the process now would cut an operation off half way. Closing the window and restarting
    /// for an update both depend on it.
    /// </summary>
    public bool HasRunningOperation => PackagesTab.HasRunningOperation;

    /// <summary>Raised when a pending close can be carried out.</summary>
    public event EventHandler? CloseRequested;

    public MainWindowViewModel(
        ServicesTabViewModel servicesTab,
        ConfigurationTabViewModel configurationTab,
        StatisticsTabViewModel statisticsTab,
        PackagesTabViewModel packagesTab,
        ISettingsRepository settingsRepository,
        IUpdateService updateService,
        TimeProvider timeProvider)
    {
        _servicesTab = servicesTab;
        _configurationTab = configurationTab;
        _statisticsTab = statisticsTab;
        _packagesTab = packagesTab;
        _settingsRepository = settingsRepository;
        _updateService = updateService;
        _updateCheckTimer = new PeriodicTimer(UpdateCheckInterval, timeProvider);

        _ = LoadSettingsAsync();
        _ = CheckForUpdateAsync();
        _ = StartPeriodicUpdateCheckAsync();

        // Start auto-refresh for all tabs
        ServicesTab.StartAutoRefresh();
        ConfigurationTab.StartAutoRefresh();
        StatisticsTab.StartAutoRefresh();

        ConfigurationTab.ConfigurationChanged += OnConfigurationChanged;
        PackagesTab.PropertyChanged += OnPackagesTabPropertyChanged;
    }

    /// <summary>
    /// Whether the window may close now. While an operation runs it may not: the user is asked whether to close
    /// once the operation has finished.
    /// </summary>
    public bool RequestClose()
    {
        if (!HasRunningOperation)
            return true;

        IsCloseQuestionVisible = !IsClosePending;
        return false;
    }

    [RelayCommand]
    private void CloseWhenFinished()
    {
        IsCloseQuestionVisible = false;
        IsClosePending = true;

        // The operation may have finished while the question was on screen.
        CloseIfPendingAndIdle();
    }

    [RelayCommand]
    private void KeepOpen()
    {
        IsCloseQuestionVisible = false;
        IsClosePending = false;
    }

    private void OnPackagesTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PackagesTabViewModel.HasRunningOperation))
            CloseIfPendingAndIdle();
    }

    private void CloseIfPendingAndIdle()
    {
        if (IsClosePending && !HasRunningOperation)
            CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A changed setting (Docker mode, working folder) or a refreshed profile takes effect in the other tabs at once.</summary>
    private void OnConfigurationChanged(object? sender, EventArgs e)
    {
        _ = ServicesTab.LoadServicesCommand.ExecuteAsync(null);
        _ = ServicesTab.LoadContainersCommand.ExecuteAsync(null);
        _ = StatisticsTab.RefreshCommand.ExecuteAsync(null);
        _ = PackagesTab.RefreshCommand.ExecuteAsync(null);
    }

    private async Task LoadSettingsAsync()
    {
        var settings = await _settingsRepository.GetAsync();
        CurrentTheme = settings.Theme;

        // Applied explicitly: a loaded value equal to the initial one raises no change.
        ApplyTheme(CurrentTheme);
    }

    partial void OnCurrentThemeChanged(ThemeMode value) => ApplyTheme(value);

    private static void ApplyTheme(ThemeMode value)
    {
        if (Avalonia.Application.Current is not null)
        {
            Avalonia.Application.Current.RequestedThemeVariant = value switch
            {
                ThemeMode.Light => ThemeVariant.Light,
                ThemeMode.Dark => ThemeVariant.Dark,
                ThemeMode.System => ThemeVariant.Default,
                _ => ThemeVariant.Default
            };
        }
    }

    [RelayCommand]
    private async Task ToggleThemeAsync()
    {
        // The button switches between Light and Dark only; from System it switches to the opposite of what is shown.
        var shownDark = CurrentTheme == ThemeMode.System
            ? Avalonia.Application.Current?.ActualThemeVariant == ThemeVariant.Dark
            : CurrentTheme == ThemeMode.Dark;
        CurrentTheme = shownDark ? ThemeMode.Light : ThemeMode.Dark;

        var settings = await _settingsRepository.GetAsync();
        settings.Theme = CurrentTheme;
        await _settingsRepository.SaveAsync(settings);
    }

    partial void OnSelectedTabIndexChanged(int value)
    {
        // Refresh data when Statistics tab is selected
        if (value == 2)
        {
            _ = StatisticsTab.RefreshCommand.ExecuteAsync(null);
        }

        // The deploy state may have been changed by another process (--mcp).
        if (value == PackagesTabIndex)
        {
            _ = PackagesTab.RefreshCommand.ExecuteAsync(null);
        }
    }

    [RelayCommand]
    private async Task CheckForUpdateAsync()
    {
        try
        {
            var update = await _updateService.CheckForUpdateAsync();
            if (update is { IsNewerThanCurrent: true })
            {
                AvailableUpdate = update;
                IsUpdateAvailable = true;
                UpdateStatusMessage = $"Version {update.TagName} available";
            }
        }
        catch
        {
            // Silent failure - network issues should not disturb the user
        }
    }

    [RelayCommand]
    private async Task DownloadAndApplyUpdateAsync()
    {
        if (AvailableUpdate is null) return;

        try
        {
            IsDownloadingUpdate = true;
            IsUpdateAvailable = false;
            UpdateBlockedMessage = null;
            UpdateStatusMessage = "Downloading update...";

            var progress = new Progress<double>(p => DownloadProgress = p);
            var stagingPath = await _updateService.DownloadUpdateAsync(AvailableUpdate, progress);

            // The restart would end a running package operation half way.
            if (HasRunningOperation)
            {
                IsDownloadingUpdate = false;
                IsUpdateAvailable = true;
                UpdateStatusMessage = UpdateBlockedMessage = Strings.UpdateBlockedByOperation;
                return;
            }

            UpdateStatusMessage = "Applying update and restarting...";
            var result = _updateService.ApplyUpdateAndRestart(stagingPath);
            if (result.IsBlocked)
            {
                IsDownloadingUpdate = false;
                IsUpdateAvailable = true;
                UpdateStatusMessage = UpdateBlockedMessage = string.Format(
                    CultureInfo.CurrentCulture,
                    Strings.UpdateBlockedByProcesses,
                    string.Join(", ", result.BlockingProcessIds));
            }
        }
        catch (Exception ex)
        {
            IsDownloadingUpdate = false;
            IsUpdateAvailable = true;
            UpdateStatusMessage = $"Update failed: {ex.Message}";
        }
    }

    private async Task StartPeriodicUpdateCheckAsync()
    {
        try
        {
            while (await _updateCheckTimer.WaitForNextTickAsync())
            {
                await CheckForUpdateAsync();
            }
        }
        catch
        {
            // Timer disposed or cancelled - silent exit
        }
    }

    public void Cleanup()
    {
        // Stop all auto-refresh timers
        ServicesTab.StopAutoRefresh();
        ConfigurationTab.StopAutoRefresh();
        StatisticsTab.StopAutoRefresh();

        // Dispose update check timer
        _updateCheckTimer.Dispose();
    }
}
