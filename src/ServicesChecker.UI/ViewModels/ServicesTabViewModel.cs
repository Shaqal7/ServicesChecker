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

public partial class ServicesTabViewModel : ViewModelBase
{
    private readonly IServiceRepository _serviceRepository;
    private readonly IWindowsServiceManager _windowsServiceManager;
    private readonly IRestEndpointChecker _restEndpointChecker;
    private readonly IDockerContainerManager _containerManager;
    private readonly ISettingsRepository _settingsRepository;
    private readonly IClipboardService _clipboardService;
    private readonly IMergedConfigurationService _mergedConfiguration;
    private readonly IDockerFeatureService _dockerFeature;

    private readonly TimeProvider _timeProvider;
    private CancellationTokenSource? _refreshCts;
    private string? _autoRefreshError;
    private readonly List<ServiceItemViewModel> _allServices = [];

    /// <summary>
    /// Writing the statuses reads <c>services.json</c> and writes it back; a service added or removed in between
    /// would be undone. The steps interleave at their awaits even on one thread, so they take turns here.
    /// </summary>
    private readonly SemaphoreSlim _servicesFileGate = new(1, 1);

    [ObservableProperty]
    private ObservableCollection<ServiceItemViewModel> _services = [];

    [ObservableProperty]
    private ServiceItemViewModel? _selectedService;

    [ObservableProperty]
    private string _filterText = string.Empty;

    [ObservableProperty]
    private bool _filterConnectingToDb;

    [ObservableProperty]
    private ObservableCollection<ContainerInfo> _containers = [];

    [ObservableProperty]
    private ContainerInfo? _selectedContainer;

    [ObservableProperty]
    private string _newServiceName = string.Empty;

    [ObservableProperty]
    private bool _newServiceIsRest;

    [ObservableProperty]
    private bool _newServiceConnectsToDb;

    /// <summary>Whether Docker items (the container bar) are shown; follows the Docker mode setting.</summary>
    [ObservableProperty]
    private bool _isDockerVisible;

    /// <summary>Why there is no container list (Docker not installed or not running); null when there is none to explain.</summary>
    [ObservableProperty]
    private string? _dockerMessage;

    public ServicesTabViewModel(
        IServiceRepository serviceRepository,
        IWindowsServiceManager windowsServiceManager,
        IRestEndpointChecker restEndpointChecker,
        IDockerContainerManager containerManager,
        ISettingsRepository settingsRepository,
        IClipboardService clipboardService,
        IMergedConfigurationService mergedConfiguration,
        IDockerFeatureService dockerFeature,
        TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _serviceRepository = serviceRepository;
        _windowsServiceManager = windowsServiceManager;
        _restEndpointChecker = restEndpointChecker;
        _containerManager = containerManager;
        _settingsRepository = settingsRepository;
        _clipboardService = clipboardService;
        _mergedConfiguration = mergedConfiguration;
        _dockerFeature = dockerFeature;

        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        await LoadServicesAsync();
        await LoadContainersAsync();
    }

    /// <summary>The loop started by the last <see cref="StartAutoRefresh"/>.</summary>
    internal Task AutoRefreshTask { get; private set; } = Task.CompletedTask;

    public virtual void StartAutoRefresh()
    {
        // At most one loop is live: a second Start replaces the first.
        StopAutoRefresh();
        _refreshCts = new CancellationTokenSource();

        // The loop keeps its own token: the field is cleared or replaced while a refresh is still running.
        AutoRefreshTask = RunAutoRefreshAsync(_refreshCts.Token);
    }

    /// <summary>
    /// Not on the thread pool: the loop resumes on the caller's context, which in the application is the UI
    /// thread, where the service list is loaded, added to and removed from and where the items are bound to the
    /// view. The status checks themselves do not hold that thread.
    /// </summary>
    private async Task RunAutoRefreshAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(5000), _timeProvider, token);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                await RefreshStatusesAsync();

                // The loop takes back only its own message, once a refresh works again.
                if (_autoRefreshError is not null && ErrorMessage == _autoRefreshError)
                    ClearError();
                _autoRefreshError = null;
            }
            catch (Exception ex)
            {
                // A failed refresh does not end the loop; the next cycle tries again. Another message shown
                // already (an unreadable services file, a failed command) is not replaced.
                if (!token.IsCancellationRequested && (ErrorMessage is null || ErrorMessage == _autoRefreshError))
                {
                    _autoRefreshError = string.Format(CultureInfo.CurrentCulture, Strings.ServicesAutoRefreshFailed, ex.Message);
                    SetError(_autoRefreshError);
                }
            }
        }
    }

    public virtual void StopAutoRefresh()
    {
        _refreshCts?.Cancel();
        _refreshCts?.Dispose();
        _refreshCts = null;
    }

    [RelayCommand]
    private async Task LoadServicesAsync()
    {
        try
        {
            IsBusy = true;
            ClearError();

            var merged = await _mergedConfiguration.GetAsync();
            _allServices.Clear();
            _allServices.AddRange(merged.Services.Select(i => ServiceItemViewModel.FromEntity(i.Item, i.Origin)));

            var unreadable = merged.Problems.FirstOrDefault(p =>
                p.File == ConfigurationFiles.Services && p.Entry == ConfigProblem.WholeFileEntry);
            if (unreadable is not null)
                SetError(string.Format(CultureInfo.CurrentCulture, Strings.ServicesFileUnreadable, unreadable.Reason));

            await RefreshStatusesAsync();
            ApplyFilter();
        }
        catch (Exception ex)
        {
            SetError($"Failed to load services: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshStatusesAsync()
    {
        // A copy: the list may change while the checks run. A service removed meanwhile is still checked, but
        // its status is no longer written to the file.
        var tasks = _allServices.ToList().Select(async service =>
        {
            if (service.IsBusy) return;

            var commandCount = service.CommandCount;
            ServiceStatus status;
            string? version = service.Version;
            string? error = null;
            try
            {
                if (service.Type == ServiceType.RestEndpoint)
                {
                    status = await _restEndpointChecker.CheckHealthAsync(service.Name);
                }
                else
                {
                    status = await _windowsServiceManager.GetStatusAsync(service.Name);
                    version = await _windowsServiceManager.GetVersionAsync(service.Name);
                }
            }
            catch (Exception ex)
            {
                status = ServiceStatus.Error;
                error = ex.Message;
            }

            // A start, stop or restart begun during the check shows its own status and checks again when done.
            if (service.IsBusy || service.CommandCount != commandCount) return;

            service.Status = status;
            service.Version = version;
            service.ErrorMessage = error;
            service.LastChecked = DateTime.UtcNow;
        });

        await Task.WhenAll(tasks);
        await PersistStatusesAsync();
    }

    private async Task RefreshSingleServiceAsync(ServiceItemViewModel service)
    {
        try
        {
            if (service.Type == ServiceType.RestEndpoint)
            {
                service.Status = await _restEndpointChecker.CheckHealthAsync(service.Name);
            }
            else
            {
                service.Status = await _windowsServiceManager.GetStatusAsync(service.Name);
                service.Version = await _windowsServiceManager.GetVersionAsync(service.Name);
            }
            service.ErrorMessage = null;
        }
        catch (Exception ex)
        {
            service.Status = ServiceStatus.Error;
            service.ErrorMessage = ex.Message;
        }

        service.LastChecked = DateTime.UtcNow;
    }

    /// <summary>
    /// Writes the last checked status of local services back to <c>services.json</c>. The file is updated entry
    /// by entry from its own content: profile items never reach it, entries that did not pass validation are
    /// kept, and an unreadable file is left untouched instead of being replaced by a partial list.
    /// </summary>
    private async Task PersistStatusesAsync()
    {
        await _servicesFileGate.WaitAsync();
        try
        {
            var local = _allServices.Where(s => !s.IsFromProfile).ToList();
            if (local.Count == 0)
                return;

            var stored = (await _serviceRepository.GetAllAsync()).ToList();
            var changed = false;
            foreach (var entry in stored)
            {
                var current = local.FirstOrDefault(s => s.Name.Equals(entry.Name, StringComparison.OrdinalIgnoreCase));
                if (current is null)
                    continue;

                var update = current.ToEntity();
                entry.Status = update.Status;
                entry.Version = update.Version;
                entry.ErrorMessage = update.ErrorMessage;
                entry.LastChecked = update.LastChecked;
                changed = true;
            }

            if (changed)
                await _serviceRepository.SaveAllAsync(stored);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The statuses are only a cache for the next start; a broken file is reported when the list is loaded.
        }
        finally
        {
            _servicesFileGate.Release();
        }
    }

    private async Task WithServicesFileAsync(Func<Task> change)
    {
        await _servicesFileGate.WaitAsync();
        try
        {
            await change();
        }
        finally
        {
            _servicesFileGate.Release();
        }
    }

    partial void OnFilterTextChanged(string value) => ApplyFilter();

    partial void OnFilterConnectingToDbChanged(bool value) => ApplyFilter();

    private void ApplyFilter()
    {
        var filtered = _allServices.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(FilterText))
        {
            filtered = filtered.Where(s => s.Name.Contains(FilterText, StringComparison.OrdinalIgnoreCase));
        }

        if (FilterConnectingToDb)
        {
            filtered = filtered.Where(s => s.IsConnectingToDb);
        }

        Services = new ObservableCollection<ServiceItemViewModel>(filtered.OrderBy(s => s.Name));
    }

    [RelayCommand]
    private async Task LoadContainersAsync()
    {
        try
        {
            var state = await _dockerFeature.GetStateAsync();
            IsDockerVisible = state.IsVisible;
            DockerMessage = null;

            if (!state.IsVisible)
            {
                Containers = [];
                SelectedContainer = null;
                return;
            }

            if (state.Availability != DockerAvailability.Running)
            {
                Containers = [];
                SelectedContainer = null;
                DockerMessage = state.Availability == DockerAvailability.NotInstalled
                    ? Strings.DockerNotInstalled
                    : Strings.DockerNotRunning;
                return;
            }

            var containers = await _containerManager.GetContainersAsync();
            Containers = new ObservableCollection<ContainerInfo>(containers);

            var settings = await _settingsRepository.GetAsync();
            SelectedContainer = Containers.FirstOrDefault(c => c.Id == settings.SelectedContainerId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Containers = [];
            SelectedContainer = null;
            DockerMessage = $"{Strings.DockerNotRunning} ({ex.Message})";
        }
    }

    [RelayCommand]
    private async Task AddServiceAsync()
    {
        if (string.IsNullOrWhiteSpace(NewServiceName))
            return;

        try
        {
            ClearError();
            var serviceName = NewServiceName.Trim();
            var isRest = NewServiceIsRest;

            // Validate Windows service exists in the system
            if (!isRest)
            {
                var exists = await _windowsServiceManager.ServiceExistsAsync(serviceName);
                if (!exists)
                {
                    SetError($"Usługa Windows '{serviceName}' nie istnieje w systemie. Sprawdź nazwę i spróbuj ponownie.");
                    return;
                }
            }

            var entity = new ServiceInfo
            {
                Name = serviceName,
                Type = isRest ? ServiceType.RestEndpoint : ServiceType.WindowsService,
                IsConnectingToDb = NewServiceConnectsToDb,
                Status = ServiceStatus.Unknown
            };

            await WithServicesFileAsync(() => _serviceRepository.AddAsync(entity));

            // A local item with the name of a profile item replaces it (spec 4.5).
            var replaced = _allServices.FirstOrDefault(s => s.IsFromProfile
                && s.Name.Equals(entity.Name, StringComparison.OrdinalIgnoreCase));
            if (replaced is not null)
                _allServices.Remove(replaced);

            _allServices.Add(ServiceItemViewModel.FromEntity(
                entity, replaced is not null ? ItemOrigin.LocalOverride : ItemOrigin.Local));

            // Clear input fields
            NewServiceName = string.Empty;
            NewServiceIsRest = false;
            NewServiceConnectsToDb = false;

            // Clear filters to ensure the newly added service is visible
            FilterText = string.Empty;
            FilterConnectingToDb = false;

            ApplyFilter();
        }
        catch (Exception ex)
        {
            SetError($"Nie udało się dodać usługi: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task RemoveServiceAsync(ServiceItemViewModel? service)
    {
        if (service == null) return;

        if (service.IsFromProfile)
        {
            SetError(string.Format(CultureInfo.CurrentCulture, Strings.ProfileItemReadOnly, service.Name));
            return;
        }

        await WithServicesFileAsync(() => _serviceRepository.RemoveAsync(service.Name));
        if (service.Origin == ItemOrigin.LocalOverride)
        {
            // The profile item of the same name shows again.
            await LoadServicesAsync();
            return;
        }

        _allServices.RemoveAll(s => s.Name == service.Name);
        ApplyFilter();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task StartServiceAsync(ServiceItemViewModel? service)
    {
        if (service == null || !service.IsWindowsService || service.IsBusy) return;

        try
        {
            service.IsBusy = true;
            service.CommandCount++;
            service.Status = ServiceStatus.StartPending;
            await _windowsServiceManager.StartAsync(service.Name);
            await RefreshSingleServiceAsync(service);
        }
        catch (Exception ex)
        {
            service.Status = ServiceStatus.Error;
            service.ErrorMessage = ex.Message;
        }
        finally
        {
            service.IsBusy = false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task StopServiceAsync(ServiceItemViewModel? service)
    {
        if (service == null || !service.IsWindowsService || service.IsBusy) return;

        try
        {
            service.IsBusy = true;
            service.CommandCount++;
            service.Status = ServiceStatus.StopPending;
            await _windowsServiceManager.StopAsync(service.Name);
            await RefreshSingleServiceAsync(service);
        }
        catch (Exception ex)
        {
            service.Status = ServiceStatus.Error;
            service.ErrorMessage = ex.Message;
        }
        finally
        {
            service.IsBusy = false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RestartServiceAsync(ServiceItemViewModel? service)
    {
        if (service == null || !service.IsWindowsService || service.IsBusy) return;

        try
        {
            service.IsBusy = true;
            service.CommandCount++;
            service.Status = ServiceStatus.StopPending;
            await _windowsServiceManager.RestartAsync(service.Name);
            await RefreshSingleServiceAsync(service);
        }
        catch (Exception ex)
        {
            service.Status = ServiceStatus.Error;
            service.ErrorMessage = ex.Message;
        }
        finally
        {
            service.IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SwitchContainerAsync()
    {
        if (SelectedContainer == null) return;

        try
        {
            IsBusy = true;
            var settings = await _settingsRepository.GetAsync();
            var currentId = settings.SelectedContainerId;

            await _containerManager.SwitchContainerAsync(currentId, SelectedContainer.Id);

            settings.SelectedContainerId = SelectedContainer.Id;
            await _settingsRepository.SaveAsync(settings);

            await LoadContainersAsync();
        }
        catch (Exception ex)
        {
            SetError($"Failed to switch container: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task StartContainerAsync()
    {
        if (SelectedContainer == null) return;

        try
        {
            IsBusy = true;
            ClearError();

            await _containerManager.StartContainerAsync(SelectedContainer.Id);

            var settings = await _settingsRepository.GetAsync();
            settings.SelectedContainerId = SelectedContainer.Id;
            await _settingsRepository.SaveAsync(settings);

            await LoadContainersAsync();
        }
        catch (Exception ex)
        {
            SetError($"Failed to start container: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task StopContainerAsync()
    {
        if (SelectedContainer == null) return;

        try
        {
            IsBusy = true;
            ClearError();

            await _containerManager.StopContainerAsync(SelectedContainer.Id);

            await LoadContainersAsync();
        }
        catch (Exception ex)
        {
            SetError($"Failed to stop container: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task CopyVersionAsync(ServiceItemViewModel? service)
    {
        if (service == null || string.IsNullOrWhiteSpace(service.Version))
        {
            SetError("No version available to copy");
            return;
        }

        try
        {
            await _clipboardService.SetTextAsync(service.Version);
            ClearError();
        }
        catch (Exception ex)
        {
            SetError($"Failed to copy version: {ex.Message}");
        }
    }
}
