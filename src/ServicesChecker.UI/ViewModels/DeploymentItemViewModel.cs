using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ServicesChecker.Domain.Entities;
using ServicesChecker.UI.Resources;

namespace ServicesChecker.UI.ViewModels;

public partial class DeploymentItemViewModel : PackageItemViewModel
{
    [ObservableProperty]
    private string _installDir = string.Empty;

    [ObservableProperty]
    private string _deployedVersion = Strings.PackagesNoValue;

    /// <summary>From the deploy state: the fetched package is not the one deployed successfully last.</summary>
    [ObservableProperty]
    private bool _isNewerFetched;

    /// <summary>An earlier run did not finish: the installation has to be restored.</summary>
    [ObservableProperty]
    private bool _needsRollback;

    [ObservableProperty]
    private bool _hasBackup;

    [ObservableProperty]
    private bool _force;

    public DeploymentItemViewModel(string name, Action<DeploymentItemViewModel, DeploymentAction> request)
        : base(name)
    {
        UpdateCommand = Command(request, DeploymentAction.Update, () => CanAct);
        DeployCommand = Command(request, DeploymentAction.Deploy, () => CanAct);
        RollbackCommand = Command(request, DeploymentAction.Rollback, () => CanAct && HasBackup);
    }

    /// <summary>The configuration the row was loaded from.</summary>
    public Deployment Configuration { get; private set; } = new();

    /// <summary>Where the package source of the deployment copies from; null when the source is not configured.</summary>
    public string? SourceLocation { get; private set; }

    /// <summary>
    /// Id of the last fetch of the source from the deploy state (<see cref="DeploymentInfo.FetchId"/>); null when
    /// nothing was fetched or what the folder holds is unknown.
    /// </summary>
    public string? FetchId { get; private set; }

    /// <summary>See <see cref="DeploymentConfirmation.FingerprintOf(Deployment, PackageSource?, string?)"/>.</summary>
    public string Fingerprint { get; private set; } = string.Empty;

    public IAsyncRelayCommand UpdateCommand { get; }
    public IAsyncRelayCommand DeployCommand { get; }
    public IAsyncRelayCommand RollbackCommand { get; }

    internal void Refresh(ConfigItem<Deployment> item, DeploymentInfo? info, MergedConfiguration configuration)
    {
        Configuration = item.Item;
        var source = DeploymentConfirmation.SourceOf(configuration, item.Item);
        SourceLocation = source?.Source;
        Fingerprint = DeploymentConfirmation.FingerprintOf(item.Item, source, configuration.PackagesRoot);
        OriginText = OriginTexts.For(item.Origin);
        InstallDir = item.Item.InstallDir;
        DeployedVersion = Version(info?.DeployedVersion, info?.DeployedAt);
        FetchedVersion = Version(info?.FetchedVersion, info?.FetchedAt);
        FetchId = info?.FetchId;
        IsNewerFetched = info?.NewerFetched ?? false;
        NeedsRollback = info?.PendingBackup ?? false;
        HasBackup = info is { BackupCount: > 0 };
    }

    protected override void OnAvailabilityChanged()
    {
        base.OnAvailabilityChanged();
        UpdateCommand.NotifyCanExecuteChanged();
        DeployCommand.NotifyCanExecuteChanged();
        RollbackCommand.NotifyCanExecuteChanged();
    }

    partial void OnHasBackupChanged(bool value) => RollbackCommand.NotifyCanExecuteChanged();

    private AsyncRelayCommand Command(
        Action<DeploymentItemViewModel, DeploymentAction> request, DeploymentAction action, Func<bool> canExecute) =>
        new(() =>
        {
            request(this, action);
            return Task.CompletedTask;
        }, canExecute);

    /// <summary>A package without a version (a whole folder) is shown by its time.</summary>
    private static string Version(string? version, DateTimeOffset? at) =>
        version ?? at?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? Strings.PackagesNoValue;
}

/// <summary>An action on a deployment that stops its services and so needs a confirmation.</summary>
public enum DeploymentAction
{
    Update,
    Deploy,
    Rollback
}
