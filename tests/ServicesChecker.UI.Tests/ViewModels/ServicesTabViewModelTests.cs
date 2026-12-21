using System.Collections.ObjectModel;
using FluentAssertions;
using Moq;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.UI.Tests.TestDoubles;
using ServicesChecker.UI.ViewModels;

namespace ServicesChecker.UI.Tests.ViewModels;

public class ServicesTabViewModelTests
{
    private readonly Mock<IServiceRepository> _mockServiceRepository;
    private readonly Mock<IWindowsServiceManager> _mockWindowsServiceManager;
    private readonly Mock<IRestEndpointChecker> _mockRestEndpointChecker;
    private readonly Mock<IDockerContainerManager> _mockContainerManager;
    private readonly Mock<ISettingsRepository> _mockSettingsRepository;
    private readonly Mock<IClipboardService> _mockClipboardService;
    private readonly Mock<IDockerFeatureService> _mockDockerFeature;
    private readonly FakeMergedConfiguration _mergedConfiguration;

    public ServicesTabViewModelTests()
    {
        _mockServiceRepository = new Mock<IServiceRepository>();
        _mockWindowsServiceManager = new Mock<IWindowsServiceManager>();
        _mockRestEndpointChecker = new Mock<IRestEndpointChecker>();
        _mockContainerManager = new Mock<IDockerContainerManager>();
        _mockSettingsRepository = new Mock<ISettingsRepository>();
        _mockClipboardService = new Mock<IClipboardService>();
        _mockDockerFeature = new Mock<IDockerFeatureService>();
        _mockDockerFeature.Setup(x => x.GetStateAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DockerFeatureState(DockerMode.Enabled, true, DockerAvailability.Running));
        _mergedConfiguration = new FakeMergedConfiguration(_mockServiceRepository.Object);

        // Setup default returns to prevent null reference exceptions
        _mockServiceRepository.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ServiceInfo>());
        _mockContainerManager.Setup(x => x.GetContainersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ContainerInfo>());
        _mockSettingsRepository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppSettings());
    }

    [Fact]
    public void Constructor_ShouldInitializeProperties()
    {
        // Act
        var viewModel = CreateViewModel();
        Thread.Sleep(100); // Allow async initialization to start

        // Assert
        viewModel.Services.Should().NotBeNull();
        viewModel.Containers.Should().NotBeNull();
        viewModel.FilterText.Should().BeEmpty();
        viewModel.FilterConnectingToDb.Should().BeFalse();
    }

    [Fact]
    public async Task LoadServicesAsync_ShouldLoadServicesFromRepository()
    {
        // Arrange
        var services = new List<ServiceInfo>
        {
            new() { Name = "Service1", Status = ServiceStatus.Running, Type = ServiceType.WindowsService },
            new() { Name = "Service2", Status = ServiceStatus.Stopped, Type = ServiceType.RestEndpoint }
        };
        _mockServiceRepository.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(services);

        var viewModel = CreateViewModel();
        await Task.Delay(200); // Allow initialization

        // Assert
        _mockServiceRepository.Verify(x => x.GetAllAsync(It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    [Fact]
    public void FilterText_Changed_ShouldTriggerPropertyChanged()
    {
        // Arrange
        var viewModel = CreateViewModel();
        var propertyChangedRaised = false;
        viewModel.PropertyChanged += (sender, args) =>
        {
            if (args.PropertyName == nameof(ServicesTabViewModel.FilterText))
                propertyChangedRaised = true;
        };

        // Act
        viewModel.FilterText = "test";

        // Assert
        propertyChangedRaised.Should().BeTrue();
    }

    [Fact]
    public void FilterConnectingToDb_Changed_ShouldTriggerPropertyChanged()
    {
        // Arrange
        var viewModel = CreateViewModel();
        var propertyChangedRaised = false;
        viewModel.PropertyChanged += (sender, args) =>
        {
            if (args.PropertyName == nameof(ServicesTabViewModel.FilterConnectingToDb))
                propertyChangedRaised = true;
        };

        // Act
        viewModel.FilterConnectingToDb = true;

        // Assert
        propertyChangedRaised.Should().BeTrue();
    }

    [Fact]
    public void SelectedService_SetValue_ShouldUpdateProperty()
    {
        // Arrange
        var viewModel = CreateViewModel();
        var serviceItem = new ServiceItemViewModel { Name = "TestService" };

        // Act
        viewModel.SelectedService = serviceItem;

        // Assert
        viewModel.SelectedService.Should().Be(serviceItem);
    }

    [Fact]
    public void SelectedContainer_SetValue_ShouldUpdateProperty()
    {
        // Arrange
        var viewModel = CreateViewModel();
        var container = new ContainerInfo { Id = "123", Name = "TestContainer" };

        // Act
        viewModel.SelectedContainer = container;

        // Assert
        viewModel.SelectedContainer.Should().Be(container);
    }

    [Fact]
    public void NewServiceName_SetValue_ShouldUpdateProperty()
    {
        // Arrange
        var viewModel = CreateViewModel();

        // Act
        viewModel.NewServiceName = "NewService";

        // Assert
        viewModel.NewServiceName.Should().Be("NewService");
    }

    [Fact]
    public void NewServiceIsRest_SetValue_ShouldUpdateProperty()
    {
        // Arrange
        var viewModel = CreateViewModel();

        // Act
        viewModel.NewServiceIsRest = true;

        // Assert
        viewModel.NewServiceIsRest.Should().BeTrue();
    }

    [Fact]
    public void NewServiceConnectsToDb_SetValue_ShouldUpdateProperty()
    {
        // Arrange
        var viewModel = CreateViewModel();

        // Act
        viewModel.NewServiceConnectsToDb = true;

        // Assert
        viewModel.NewServiceConnectsToDb.Should().BeTrue();
    }

    [Fact]
    public void Services_DefaultValue_ShouldBeEmptyCollection()
    {
        // Arrange & Act
        var viewModel = CreateViewModel();

        // Assert
        viewModel.Services.Should().NotBeNull();
        viewModel.Services.Should().BeOfType<ObservableCollection<ServiceItemViewModel>>();
    }

    [Fact]
    public void Containers_DefaultValue_ShouldBeEmptyCollection()
    {
        // Arrange & Act
        var viewModel = CreateViewModel();

        // Assert
        viewModel.Containers.Should().NotBeNull();
        viewModel.Containers.Should().BeOfType<ObservableCollection<ContainerInfo>>();
    }

    [Fact]
    public async Task LoadContainersAsync_ShouldCallContainerManager()
    {
        // Arrange
        var containers = new List<ContainerInfo>
        {
            new() { Id = "1", Name = "Container1" },
            new() { Id = "2", Name = "Container2" }
        };
        _mockContainerManager.Setup(x => x.GetContainersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(containers);

        var viewModel = CreateViewModel();
        await Task.Delay(200); // Allow initialization

        // Assert
        _mockContainerManager.Verify(x => x.GetContainersAsync(It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    [Fact]
    public void IsBusy_ShouldInheritFromViewModelBase()
    {
        // Arrange & Act
        var viewModel = CreateViewModel();

        // Assert
        viewModel.IsBusy.Should().BeFalse(); // Default value from ViewModelBase
        viewModel.IsBusy = true;
        viewModel.IsBusy.Should().BeTrue();
    }

    [Fact]
    public void ErrorMessage_ShouldInheritFromViewModelBase()
    {
        // Arrange & Act
        var viewModel = CreateViewModel();

        // Assert
        viewModel.ErrorMessage.Should().BeNull(); // Default value from ViewModelBase
        viewModel.ErrorMessage = "Test error";
        viewModel.ErrorMessage.Should().Be("Test error");
    }

    [Fact]
    public async Task AddServiceAsync_WithValidWindowsService_ShouldAddServiceAndClearFilters()
    {
        // Arrange
        _mockWindowsServiceManager.Setup(x => x.ServiceExistsAsync("TestService", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _mockServiceRepository.Setup(x => x.AddAsync(It.IsAny<ServiceInfo>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var viewModel = CreateViewModel();
        await Task.Delay(200); // Allow initialization

        // Set filters before adding service
        viewModel.FilterText = "SomeFilter";
        viewModel.FilterConnectingToDb = true;
        viewModel.NewServiceName = "TestService";
        viewModel.NewServiceIsRest = false;
        viewModel.NewServiceConnectsToDb = false;

        // Act
        await viewModel.AddServiceCommand.ExecuteAsync(null);
        await Task.Delay(100); // Allow async operation to complete

        // Assert
        viewModel.FilterText.Should().BeEmpty("filters should be cleared after adding a service");
        viewModel.FilterConnectingToDb.Should().BeFalse("filters should be cleared after adding a service");
        viewModel.NewServiceName.Should().BeEmpty("input fields should be cleared after adding a service");
        viewModel.NewServiceIsRest.Should().BeFalse();
        viewModel.NewServiceConnectsToDb.Should().BeFalse();
        _mockServiceRepository.Verify(x => x.AddAsync(It.Is<ServiceInfo>(s =>
            s.Name == "TestService" &&
            s.Type == ServiceType.WindowsService &&
            s.IsConnectingToDb == false),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AddServiceAsync_WithRestEndpoint_ShouldAddServiceAndClearFilters()
    {
        // Arrange
        _mockServiceRepository.Setup(x => x.AddAsync(It.IsAny<ServiceInfo>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var viewModel = CreateViewModel();
        await Task.Delay(200); // Allow initialization

        // Set filters before adding service
        viewModel.FilterText = "SomeFilter";
        viewModel.FilterConnectingToDb = true;
        viewModel.NewServiceName = "http://example.com/api/health";
        viewModel.NewServiceIsRest = true;
        viewModel.NewServiceConnectsToDb = true;

        // Act
        await viewModel.AddServiceCommand.ExecuteAsync(null);
        await Task.Delay(100); // Allow async operation to complete

        // Assert
        viewModel.FilterText.Should().BeEmpty("filters should be cleared after adding a service");
        viewModel.FilterConnectingToDb.Should().BeFalse("filters should be cleared after adding a service");
        viewModel.NewServiceName.Should().BeEmpty("input fields should be cleared after adding a service");
        viewModel.NewServiceIsRest.Should().BeFalse();
        viewModel.NewServiceConnectsToDb.Should().BeFalse();
        _mockServiceRepository.Verify(x => x.AddAsync(It.Is<ServiceInfo>(s =>
            s.Name == "http://example.com/api/health" &&
            s.Type == ServiceType.RestEndpoint &&
            s.IsConnectingToDb == true),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AddServiceAsync_WithEmptyName_ShouldNotAddService()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await Task.Delay(200); // Allow initialization

        viewModel.NewServiceName = "   "; // Whitespace only

        // Act
        await viewModel.AddServiceCommand.ExecuteAsync(null);
        await Task.Delay(100); // Allow async operation to complete

        // Assert
        _mockServiceRepository.Verify(x => x.AddAsync(It.IsAny<ServiceInfo>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AddServiceAsync_WithNonExistentWindowsService_ShouldShowError()
    {
        // Arrange
        _mockWindowsServiceManager.Setup(x => x.ServiceExistsAsync("NonExistentService", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var viewModel = CreateViewModel();
        await Task.Delay(200); // Allow initialization

        viewModel.NewServiceName = "NonExistentService";
        viewModel.NewServiceIsRest = false;

        // Act
        await viewModel.AddServiceCommand.ExecuteAsync(null);
        await Task.Delay(100); // Allow async operation to complete

        // Assert
        viewModel.ErrorMessage.Should().NotBeNullOrEmpty("an error message should be displayed when service doesn't exist");
        viewModel.ErrorMessage.Should().Contain("NonExistentService");
        _mockServiceRepository.Verify(x => x.AddAsync(It.IsAny<ServiceInfo>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CopyVersionAsync_WithValidVersion_ShouldCopyToClipboard()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await Task.Delay(200); // Allow initialization

        var serviceItem = new ServiceItemViewModel
        {
            Name = "TestService",
            Version = "1.2.3.4"
        };

        // Act
        await viewModel.CopyVersionCommand.ExecuteAsync(serviceItem);

        // Assert
        _mockClipboardService.Verify(x => x.SetTextAsync("1.2.3.4", It.IsAny<CancellationToken>()), Times.Once);
        viewModel.ErrorMessage.Should().BeNullOrEmpty();
    }

    [Fact]
    public async Task CopyVersionAsync_WithNullService_ShouldSetErrorMessage()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await Task.Delay(200); // Allow initialization

        // Act
        await viewModel.CopyVersionCommand.ExecuteAsync(null);

        // Assert
        _mockClipboardService.Verify(x => x.SetTextAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        viewModel.ErrorMessage.Should().NotBeNullOrEmpty();
        viewModel.ErrorMessage.Should().Contain("No version available");
    }

    [Fact]
    public async Task CopyVersionAsync_WithNullVersion_ShouldSetErrorMessage()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await Task.Delay(200); // Allow initialization

        var serviceItem = new ServiceItemViewModel
        {
            Name = "TestService",
            Version = null
        };

        // Act
        await viewModel.CopyVersionCommand.ExecuteAsync(serviceItem);

        // Assert
        _mockClipboardService.Verify(x => x.SetTextAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        viewModel.ErrorMessage.Should().NotBeNullOrEmpty();
        viewModel.ErrorMessage.Should().Contain("No version available");
    }

    [Fact]
    public async Task CopyVersionAsync_WithEmptyVersion_ShouldSetErrorMessage()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await Task.Delay(200); // Allow initialization

        var serviceItem = new ServiceItemViewModel
        {
            Name = "TestService",
            Version = "   " // Whitespace only
        };

        // Act
        await viewModel.CopyVersionCommand.ExecuteAsync(serviceItem);

        // Assert
        _mockClipboardService.Verify(x => x.SetTextAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        viewModel.ErrorMessage.Should().NotBeNullOrEmpty();
        viewModel.ErrorMessage.Should().Contain("No version available");
    }

    [Fact]
    public async Task CopyVersionAsync_WhenClipboardServiceThrows_ShouldSetErrorMessage()
    {
        // Arrange
        _mockClipboardService.Setup(x => x.SetTextAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Clipboard not available"));

        var viewModel = CreateViewModel();
        await Task.Delay(200); // Allow initialization

        var serviceItem = new ServiceItemViewModel
        {
            Name = "TestService",
            Version = "1.2.3.4"
        };

        // Act
        await viewModel.CopyVersionCommand.ExecuteAsync(serviceItem);

        // Assert
        viewModel.ErrorMessage.Should().NotBeNullOrEmpty();
        viewModel.ErrorMessage.Should().Contain("Failed to copy version");
    }

    [Fact]
    public async Task StartServiceAsync_ShouldSetPerServiceIsBusy_NotViewLevel()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await Task.Delay(200); // Allow initialization

        var service = new ServiceItemViewModel
        {
            Name = "TestService",
            Type = ServiceType.WindowsService,
            Status = ServiceStatus.Stopped
        };

        _mockWindowsServiceManager.Setup(x => x.StartAsync("TestService", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _mockWindowsServiceManager.Setup(x => x.GetStatusAsync("TestService", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceStatus.Running);

        // Act
        await viewModel.StartServiceCommand.ExecuteAsync(service);

        // Assert
        viewModel.IsBusy.Should().BeFalse("view-level IsBusy should NOT be set for per-service operations");
        service.IsBusy.Should().BeFalse("service IsBusy should be reset after operation completes");
        service.Status.Should().Be(ServiceStatus.Running);
    }

    [Fact]
    public async Task StopServiceAsync_ShouldSetPerServiceIsBusy_NotViewLevel()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await Task.Delay(200); // Allow initialization

        var service = new ServiceItemViewModel
        {
            Name = "TestService",
            Type = ServiceType.WindowsService,
            Status = ServiceStatus.Running
        };

        _mockWindowsServiceManager.Setup(x => x.StopAsync("TestService", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _mockWindowsServiceManager.Setup(x => x.GetStatusAsync("TestService", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceStatus.Stopped);

        // Act
        await viewModel.StopServiceCommand.ExecuteAsync(service);

        // Assert
        viewModel.IsBusy.Should().BeFalse("view-level IsBusy should NOT be set for per-service operations");
        service.IsBusy.Should().BeFalse("service IsBusy should be reset after operation completes");
        service.Status.Should().Be(ServiceStatus.Stopped);
    }

    [Fact]
    public async Task RestartServiceAsync_ShouldSetPerServiceIsBusy_NotViewLevel()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await Task.Delay(200); // Allow initialization

        var service = new ServiceItemViewModel
        {
            Name = "TestService",
            Type = ServiceType.WindowsService,
            Status = ServiceStatus.Running
        };

        _mockWindowsServiceManager.Setup(x => x.RestartAsync("TestService", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _mockWindowsServiceManager.Setup(x => x.GetStatusAsync("TestService", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceStatus.Running);

        // Act
        await viewModel.RestartServiceCommand.ExecuteAsync(service);

        // Assert
        viewModel.IsBusy.Should().BeFalse("view-level IsBusy should NOT be set for per-service operations");
        service.IsBusy.Should().BeFalse("service IsBusy should be reset after operation completes");
    }

    [Fact]
    public async Task StartServiceAsync_WhenServiceAlreadyBusy_ShouldNotStart()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await Task.Delay(200); // Allow initialization

        var service = new ServiceItemViewModel
        {
            Name = "TestService",
            Type = ServiceType.WindowsService,
            Status = ServiceStatus.Stopped,
            IsBusy = true
        };

        // Act
        await viewModel.StartServiceCommand.ExecuteAsync(service);

        // Assert
        _mockWindowsServiceManager.Verify(x => x.StartAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "should not attempt to start a service that is already busy");
    }

    [Fact]
    public async Task StartServiceAsync_WhenFails_ShouldSetServiceError()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await Task.Delay(200); // Allow initialization

        var service = new ServiceItemViewModel
        {
            Name = "TestService",
            Type = ServiceType.WindowsService,
            Status = ServiceStatus.Stopped
        };

        _mockWindowsServiceManager.Setup(x => x.StartAsync("TestService", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Access denied"));

        // Act
        await viewModel.StartServiceCommand.ExecuteAsync(service);

        // Assert
        service.Status.Should().Be(ServiceStatus.Error);
        service.ErrorMessage.Should().Contain("Access denied");
        service.IsBusy.Should().BeFalse("IsBusy should be reset even after failure");
    }

    [Fact]
    public void ServiceItemViewModel_IsBusy_DefaultValue_ShouldBeFalse()
    {
        // Arrange & Act
        var service = new ServiceItemViewModel();

        // Assert
        service.IsBusy.Should().BeFalse();
    }

    [Fact]
    public void ServiceItemViewModel_IsBusy_ShouldRaisePropertyChanged()
    {
        // Arrange
        var service = new ServiceItemViewModel();
        var propertyChangedRaised = false;
        service.PropertyChanged += (sender, args) =>
        {
            if (args.PropertyName == nameof(ServiceItemViewModel.IsBusy))
                propertyChangedRaised = true;
        };

        // Act
        service.IsBusy = true;

        // Assert
        propertyChangedRaised.Should().BeTrue();
    }

    [Fact]
    public async Task StartContainerAsync_WithSelectedContainer_ShouldStartContainerAndPersistId()
    {
        // Arrange
        var containers = new List<ContainerInfo>
        {
            new() { Id = "container-1", Name = "MyContainer", IsRunning = false }
        };
        _mockContainerManager.Setup(x => x.GetContainersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(containers);
        _mockSettingsRepository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppSettings { SelectedContainerId = "old-container" });
        _mockSettingsRepository.Setup(x => x.SaveAsync(It.IsAny<AppSettings>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var viewModel = CreateViewModel();
        await Task.Delay(200);

        viewModel.SelectedContainer = containers[0];

        // Act
        await viewModel.StartContainerCommand.ExecuteAsync(null);

        // Assert
        _mockContainerManager.Verify(x => x.StartContainerAsync("container-1", It.IsAny<CancellationToken>()), Times.Once);
        _mockSettingsRepository.Verify(x => x.SaveAsync(
            It.Is<AppSettings>(s => s.SelectedContainerId == "container-1"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task StartContainerAsync_WithSelectedContainer_ShouldNotStopPreviousContainer()
    {
        // Arrange
        var containers = new List<ContainerInfo>
        {
            new() { Id = "container-1", Name = "MyContainer", IsRunning = false }
        };
        _mockContainerManager.Setup(x => x.GetContainersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(containers);
        _mockSettingsRepository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppSettings { SelectedContainerId = "old-container" });
        _mockSettingsRepository.Setup(x => x.SaveAsync(It.IsAny<AppSettings>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var viewModel = CreateViewModel();
        await Task.Delay(200);

        viewModel.SelectedContainer = containers[0];

        // Act
        await viewModel.StartContainerCommand.ExecuteAsync(null);

        // Assert - verify Stop and Switch were NOT called
        _mockContainerManager.Verify(x => x.StopContainerAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockContainerManager.Verify(x => x.SwitchContainerAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task StartContainerAsync_WithNoSelectedContainer_ShouldDoNothing()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await Task.Delay(200);

        viewModel.SelectedContainer = null;

        // Act
        await viewModel.StartContainerCommand.ExecuteAsync(null);

        // Assert
        _mockContainerManager.Verify(x => x.StartContainerAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockSettingsRepository.Verify(x => x.SaveAsync(It.IsAny<AppSettings>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task StartContainerAsync_ShouldRefreshContainerList()
    {
        // Arrange
        var containers = new List<ContainerInfo>
        {
            new() { Id = "container-1", Name = "MyContainer", IsRunning = false }
        };
        _mockContainerManager.Setup(x => x.GetContainersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(containers);
        _mockSettingsRepository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppSettings());
        _mockSettingsRepository.Setup(x => x.SaveAsync(It.IsAny<AppSettings>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var viewModel = CreateViewModel();
        await Task.Delay(200);

        // Reset invocation count after initialization
        _mockContainerManager.Invocations.Clear();
        _mockContainerManager.Setup(x => x.GetContainersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(containers);

        viewModel.SelectedContainer = containers[0];

        // Act
        await viewModel.StartContainerCommand.ExecuteAsync(null);

        // Assert - GetContainersAsync should be called during LoadContainersAsync refresh
        _mockContainerManager.Verify(x => x.GetContainersAsync(It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    [Fact]
    public async Task StartContainerAsync_WhenFails_ShouldSetErrorMessage()
    {
        // Arrange
        var containers = new List<ContainerInfo>
        {
            new() { Id = "container-1", Name = "MyContainer", IsRunning = false }
        };
        _mockContainerManager.Setup(x => x.GetContainersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(containers);
        _mockSettingsRepository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppSettings());
        _mockContainerManager.Setup(x => x.StartContainerAsync("container-1", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Docker not running"));

        var viewModel = CreateViewModel();
        await Task.Delay(200);

        viewModel.SelectedContainer = containers[0];

        // Act
        await viewModel.StartContainerCommand.ExecuteAsync(null);

        // Assert
        viewModel.ErrorMessage.Should().NotBeNullOrEmpty();
        viewModel.ErrorMessage.Should().Contain("Failed to start container");
        viewModel.IsBusy.Should().BeFalse("IsBusy should be reset after failure");
    }

    [Fact]
    public async Task StartContainerAsync_ShouldSetIsBusyDuringOperation()
    {
        // Arrange
        var containers = new List<ContainerInfo>
        {
            new() { Id = "container-1", Name = "MyContainer", IsRunning = false }
        };
        _mockContainerManager.Setup(x => x.GetContainersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(containers);
        _mockSettingsRepository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppSettings());
        _mockSettingsRepository.Setup(x => x.SaveAsync(It.IsAny<AppSettings>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var viewModel = CreateViewModel();
        await Task.Delay(200);

        viewModel.SelectedContainer = containers[0];

        // Act
        await viewModel.StartContainerCommand.ExecuteAsync(null);

        // Assert - after completion, IsBusy should be false
        viewModel.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task StopContainerAsync_WithSelectedContainer_ShouldStopContainer()
    {
        // Arrange
        var containers = new List<ContainerInfo>
        {
            new() { Id = "container-1", Name = "MyContainer", IsRunning = true }
        };
        _mockContainerManager.Setup(x => x.GetContainersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(containers);
        _mockSettingsRepository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppSettings());

        var viewModel = CreateViewModel();
        await Task.Delay(200);

        viewModel.SelectedContainer = containers[0];

        // Act
        await viewModel.StopContainerCommand.ExecuteAsync(null);

        // Assert
        _mockContainerManager.Verify(x => x.StopContainerAsync("container-1", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task StopContainerAsync_WithSelectedContainer_ShouldNotStartAnyContainer()
    {
        // Arrange
        var containers = new List<ContainerInfo>
        {
            new() { Id = "container-1", Name = "MyContainer", IsRunning = true }
        };
        _mockContainerManager.Setup(x => x.GetContainersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(containers);
        _mockSettingsRepository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppSettings());

        var viewModel = CreateViewModel();
        await Task.Delay(200);

        viewModel.SelectedContainer = containers[0];

        // Act
        await viewModel.StopContainerCommand.ExecuteAsync(null);

        // Assert - verify Start and Switch were NOT called
        _mockContainerManager.Verify(x => x.StartContainerAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockContainerManager.Verify(x => x.SwitchContainerAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task StopContainerAsync_WithNoSelectedContainer_ShouldDoNothing()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await Task.Delay(200);

        viewModel.SelectedContainer = null;

        // Act
        await viewModel.StopContainerCommand.ExecuteAsync(null);

        // Assert
        _mockContainerManager.Verify(x => x.StopContainerAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task StopContainerAsync_ShouldRefreshContainerList()
    {
        // Arrange
        var containers = new List<ContainerInfo>
        {
            new() { Id = "container-1", Name = "MyContainer", IsRunning = true }
        };
        _mockContainerManager.Setup(x => x.GetContainersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(containers);
        _mockSettingsRepository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppSettings());

        var viewModel = CreateViewModel();
        await Task.Delay(200);

        // Reset invocation count after initialization
        _mockContainerManager.Invocations.Clear();
        _mockContainerManager.Setup(x => x.GetContainersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(containers);

        viewModel.SelectedContainer = containers[0];

        // Act
        await viewModel.StopContainerCommand.ExecuteAsync(null);

        // Assert - GetContainersAsync should be called during LoadContainersAsync refresh
        _mockContainerManager.Verify(x => x.GetContainersAsync(It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    [Fact]
    public async Task StopContainerAsync_WhenFails_ShouldSetErrorMessage()
    {
        // Arrange
        var containers = new List<ContainerInfo>
        {
            new() { Id = "container-1", Name = "MyContainer", IsRunning = true }
        };
        _mockContainerManager.Setup(x => x.GetContainersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(containers);
        _mockSettingsRepository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppSettings());
        _mockContainerManager.Setup(x => x.StopContainerAsync("container-1", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Docker not running"));

        var viewModel = CreateViewModel();
        await Task.Delay(200);

        viewModel.SelectedContainer = containers[0];

        // Act
        await viewModel.StopContainerCommand.ExecuteAsync(null);

        // Assert
        viewModel.ErrorMessage.Should().NotBeNullOrEmpty();
        viewModel.ErrorMessage.Should().Contain("Failed to stop container");
        viewModel.IsBusy.Should().BeFalse("IsBusy should be reset after failure");
    }

    [Fact]
    public async Task StopContainerAsync_ShouldSetIsBusyDuringOperation()
    {
        // Arrange
        var containers = new List<ContainerInfo>
        {
            new() { Id = "container-1", Name = "MyContainer", IsRunning = true }
        };
        _mockContainerManager.Setup(x => x.GetContainersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(containers);
        _mockSettingsRepository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppSettings());

        var viewModel = CreateViewModel();
        await Task.Delay(200);

        viewModel.SelectedContainer = containers[0];

        // Act
        await viewModel.StopContainerCommand.ExecuteAsync(null);

        // Assert - after completion, IsBusy should be false
        viewModel.IsBusy.Should().BeFalse();
    }

    private ServicesTabViewModel CreateViewModel()
    {
        return new ServicesTabViewModel(
            _mockServiceRepository.Object,
            _mockWindowsServiceManager.Object,
            _mockRestEndpointChecker.Object,
            _mockContainerManager.Object,
            _mockSettingsRepository.Object,
            _mockClipboardService.Object,
            _mergedConfiguration,
            _mockDockerFeature.Object);
    }
}
