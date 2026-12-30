using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.UI.Resources;

namespace ServicesChecker.UI.ViewModels;

/// <summary>
/// A row of the Packages tab. A row is busy from the start of its operation until it is reloaded after it;
/// the rows are independent of each other.
/// </summary>
public abstract partial class PackageItemViewModel : ObservableObject
{
    private CancellationTokenSource? _cancellation;
    private bool _canCancel;
    private string? _progressText;
    private string? _lastResultText;
    private string _stateText = string.Empty;

    [ObservableProperty]
    private string _originText = string.Empty;

    [ObservableProperty]
    private string _fetchedVersion = Strings.PackagesNoValue;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isRootAvailable;

    protected PackageItemViewModel(string name)
    {
        Name = name;
        CancelCommand = new RelayCommand(Cancel, () => _canCancel);
    }

    public string Name { get; }

    public bool CanAct => !IsBusy && IsRootAvailable;

    /// <summary>The progress of the running operation, else the result of the last one, else what the state says.</summary>
    public string StatusText => _progressText ?? _lastResultText ?? _stateText;

    public IRelayCommand CancelCommand { get; }

    /// <summary>Marks the row busy with an operation that <see cref="CancelCommand"/> cancels.</summary>
    internal void Start(CancellationTokenSource cancellation)
    {
        _cancellation = cancellation;
        SetCanCancel(true);
        _lastResultText = null;
        SetProgress(Strings.PackagesOperationRunning);
        IsBusy = true;
    }

    /// <summary>Shows a progress event; events that arrive after the operation ended are ignored.</summary>
    internal void Show(OperationProgress progress, CancellationTokenSource operation)
    {
        if (!ReferenceEquals(_cancellation, operation))
            return;

        // Cancellation is not honoured once programs are being closed or services stopped.
        if (progress.Code is DeploymentCodes.StepCloseProcesses or DeploymentCodes.StepStopService)
            SetCanCancel(false);

        SetProgress(ReportTexts.Progress(progress.Code, progress.Arguments));
    }

    /// <summary>The operation ended (with a report, unless it threw); the row stays busy until <see cref="Release"/>.</summary>
    internal void Complete(OperationStatus? status)
    {
        _cancellation = null;
        SetCanCancel(false);
        _lastResultText = status is { } value ? ReportTexts.Status(value) : null;
        SetProgress(null);
    }

    internal void Release() => IsBusy = false;

    protected void SetStateText(string text)
    {
        _stateText = text;
        OnPropertyChanged(nameof(StatusText));
    }

    protected virtual void OnAvailabilityChanged() => OnPropertyChanged(nameof(CanAct));

    partial void OnIsBusyChanged(bool value) => OnAvailabilityChanged();

    partial void OnIsRootAvailableChanged(bool value) => OnAvailabilityChanged();

    private void SetProgress(string? text)
    {
        _progressText = text;
        OnPropertyChanged(nameof(StatusText));
    }

    private void Cancel()
    {
        _cancellation?.Cancel();
        SetCanCancel(false);
    }

    private void SetCanCancel(bool value)
    {
        _canCancel = value;
        CancelCommand.NotifyCanExecuteChanged();
    }
}
