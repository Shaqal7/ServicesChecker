using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.UI.Resources;

namespace ServicesChecker.UI.ViewModels;

/// <summary>
/// The Packages tab: fetch sources, update, deploy and roll back deployments (spec 5.9). Services run on
/// thread-pool threads; the view model is changed only on the thread that called it (the UI thread).
/// </summary>
public partial class PackagesTabViewModel : ViewModelBase
{
    private readonly IMergedConfigurationService _configuration;
    private readonly IPackageFetchService _fetchService;
    private readonly IDeploymentService _deploymentService;
    private int _loadVersion;
    private CancellationTokenSource? _fetchAll;

    [ObservableProperty]
    private bool _hasLoaded;

    [ObservableProperty]
    private bool _isEmpty;

    [ObservableProperty]
    private bool _isPackagesRootMissing;

    [ObservableProperty]
    private bool _isFetchingAll;

    /// <summary>The "force" option of "Fetch" and "Fetch all".</summary>
    [ObservableProperty]
    private bool _forceFetch;

    /// <summary>The action waiting for the user's confirmation; null when there is none.</summary>
    [ObservableProperty]
    private DeploymentConfirmation? _confirmation;

    public ObservableCollection<PackageSourceItemViewModel> Sources { get; } = [];
    public ObservableCollection<DeploymentItemViewModel> Deployments { get; } = [];
    public ObservableCollection<string> ConfigurationProblems { get; } = [];

    /// <summary>The reports of the operation that finished last (one per source for "Fetch all").</summary>
    public ObservableCollection<ReportViewModel> Reports { get; } = [];

    public bool HasRunningOperation => Sources.Any(s => s.IsBusy) || Deployments.Any(d => d.IsBusy);

    public PackagesTabViewModel(
        IMergedConfigurationService configuration,
        IPackageFetchService fetchService,
        IDeploymentService deploymentService)
    {
        _configuration = configuration;
        _fetchService = fetchService;
        _deploymentService = deploymentService;

        _ = LoadAsync();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task RefreshAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        var version = ++_loadVersion;
        try
        {
            var snapshot = await Task.Run(ReadAsync);

            // A later load has newer data.
            if (version == _loadVersion)
                Apply(snapshot);
        }
        catch (Exception ex)
        {
            SetError(string.Format(CultureInfo.CurrentCulture, Strings.PackagesLoadFailed, ex.Message));
        }
        finally
        {
            HasLoaded = true;
        }
    }

    private async Task<Snapshot> ReadAsync()
    {
        var merged = await _configuration.GetAsync();

        var sources = new List<(ConfigItem<PackageSource>, FetchedPackageInfo?)>();
        foreach (var item in merged.PackageSources)
            sources.Add((item, await _fetchService.GetFetchedAsync(item.Item.Name)));

        var deployments = new List<(ConfigItem<Deployment>, DeploymentInfo?)>();
        foreach (var item in merged.Deployments)
            deployments.Add((item, await _deploymentService.GetInfoAsync(item.Item.Name)));

        return new Snapshot(merged, sources, deployments);
    }

    private void Apply(Snapshot snapshot)
    {
        var rootAvailable = snapshot.Configuration.PackagesRoot is not null;

        Reconcile(
            Sources,
            snapshot.Sources,
            entry => entry.Item.Item.Name,
            name => Watch(new PackageSourceItemViewModel(name, FetchAsync)),
            (row, entry) =>
            {
                row.IsRootAvailable = rootAvailable;
                row.Update(entry.Item, entry.Fetched);
            });
        Reconcile(
            Deployments,
            snapshot.Deployments,
            entry => entry.Item.Item.Name,
            name => Watch(new DeploymentItemViewModel(name, RequestConfirmation)),
            (row, entry) =>
            {
                row.IsRootAvailable = rootAvailable;
                row.Refresh(entry.Item, entry.Info, snapshot.Configuration);
            });

        ConfigurationProblems.Clear();
        foreach (var problem in snapshot.Configuration.Problems)
        {
            ConfigurationProblems.Add(string.Format(
                CultureInfo.CurrentCulture, Strings.ConfigProblemFormat, problem.File, problem.Entry, problem.Reason));
        }

        IsPackagesRootMissing = !rootAvailable;
        IsEmpty = Sources.Count == 0 && Deployments.Count == 0;
        FetchAllCommand.NotifyCanExecuteChanged();

        // A confirmation never stays on screen after what it lists has changed.
        if (Confirmation is { } pending
            && (!Deployments.Contains(pending.Item) || pending.Fingerprint != pending.Item.Fingerprint))
        {
            Confirmation = null;
        }
    }

    /// <summary>
    /// Brings the rows in line with the configuration. A row of the same name is kept, so a running operation
    /// keeps its row (also when the item left the configuration, until a reload after the operation).
    /// </summary>
    private static void Reconcile<TRow, TEntry>(
        ObservableCollection<TRow> rows,
        IReadOnlyList<TEntry> entries,
        Func<TEntry, string> nameOf,
        Func<string, TRow> create,
        Action<TRow, TEntry> update)
        where TRow : PackageItemViewModel
    {
        var names = entries.Select(nameOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = rows.Count - 1; i >= 0; i--)
        {
            if (!names.Contains(rows[i].Name) && !rows[i].IsBusy)
                rows.RemoveAt(i);
        }

        for (var i = 0; i < entries.Count; i++)
        {
            var name = nameOf(entries[i]);
            var row = rows.FirstOrDefault(r => r.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            var position = Math.Min(i, rows.Count);
            if (row is null)
            {
                row = create(name);
                update(row, entries[i]);
                rows.Insert(position, row);
                continue;
            }

            update(row, entries[i]);
            var current = rows.IndexOf(row);
            if (current != position && position < rows.Count)
                rows.Move(current, position);
        }
    }

    private TRow Watch<TRow>(TRow row)
        where TRow : PackageItemViewModel
    {
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(PackageItemViewModel.IsBusy))
                return;
            OnPropertyChanged(nameof(HasRunningOperation));
            FetchAllCommand.NotifyCanExecuteChanged();
        };
        return row;
    }

    private Task FetchAsync(PackageSourceItemViewModel source)
    {
        if (!source.CanAct)
            return Task.CompletedTask;

        var force = ForceFetch;
        return RunAsync([source], new CancellationTokenSource(), async (progress, cancellationToken) =>
            [(await _fetchService.FetchAsync(source.Name, force, progress, cancellationToken)).Report]);
    }

    private bool CanFetchAll() =>
        !IsPackagesRootMissing && Sources.Count > 0 && Sources.All(s => s.CanAct);

    [RelayCommand(CanExecute = nameof(CanFetchAll), AllowConcurrentExecutions = true)]
    private async Task FetchAllAsync()
    {
        if (!CanFetchAll())
            return;

        var force = ForceFetch;
        var cancellation = new CancellationTokenSource();
        _fetchAll = cancellation;
        IsFetchingAll = true;
        try
        {
            await RunAsync([.. Sources], cancellation, async (progress, cancellationToken) =>
                (await _fetchService.FetchAllAsync(force, progress, cancellationToken)).Select(r => r.Report).ToList());
        }
        finally
        {
            _fetchAll = null;
            IsFetchingAll = false;
        }
    }

    [RelayCommand]
    private void CancelFetchAll() => _fetchAll?.Cancel();

    private void RequestConfirmation(DeploymentItemViewModel deployment, DeploymentAction action)
    {
        if (deployment.CanAct)
            Confirmation = new DeploymentConfirmation(deployment, action);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ConfirmAsync()
    {
        var confirmed = Confirmation;
        Confirmation = null;
        if (confirmed is null || !confirmed.Item.CanAct)
            return Task.CompletedTask;

        var name = confirmed.Item.Name;
        return RunAsync([confirmed.Item], new CancellationTokenSource(), async (progress, cancellationToken) =>
        {
            // The service reads the configuration again: run only what was shown.
            var configuration = await _configuration.GetAsync();
            if (DeploymentConfirmation.FingerprintOf(configuration, name) != confirmed.Fingerprint)
                return null;

            return
            [
                confirmed.Action switch
                {
                    DeploymentAction.Update => await _deploymentService.UpdateAsync(name, confirmed.Force, progress, cancellationToken),
                    DeploymentAction.Deploy => await _deploymentService.DeployAsync(name, confirmed.Force, progress, cancellationToken),
                    _ => await _deploymentService.RollbackAsync(name, progress, cancellationToken)
                }
            ];
        });
    }

    [RelayCommand]
    private void CancelConfirmation() => Confirmation = null;

    [RelayCommand]
    private void CloseReports() => Reports.Clear();

    /// <summary>
    /// Runs one operation for the given rows: they are busy until the tab is reloaded after it. Progress is
    /// shown in the row named by its target, the reports in the report panel. An operation that returns null did
    /// not run because the configuration is no longer the confirmed one.
    /// </summary>
    private async Task RunAsync(
        IReadOnlyList<PackageItemViewModel> rows,
        CancellationTokenSource cancellation,
        Func<IProgress<OperationProgress>, CancellationToken, Task<List<OperationReport>?>> operation)
    {
        ClearError();
        foreach (var row in rows)
            row.Start(cancellation);

        // Created here, so the events are delivered on this (the UI) thread.
        var progress = new Progress<OperationProgress>(p =>
        {
            var row = rows.Count == 1
                ? rows[0]
                : rows.FirstOrDefault(r => r.Name.Equals(p.Target, StringComparison.OrdinalIgnoreCase));
            row?.Show(p, cancellation);
        });

        var reports = new List<OperationReport>();
        try
        {
            var result = await Task.Run(() => operation(progress, cancellation.Token));
            if (result is null)
            {
                SetError(Strings.PackagesConfirmationOutdated);
            }
            else
            {
                reports = result;
                Reports.Clear();
                foreach (var report in reports)
                    Reports.Add(new ReportViewModel(report));
            }
        }
        catch (Exception ex)
        {
            SetError(string.Format(CultureInfo.CurrentCulture, Strings.PackagesOperationFailed, ex.Message));
        }
        finally
        {
            foreach (var row in rows)
            {
                var report = rows.Count == 1
                    ? reports.FirstOrDefault()
                    : reports.FirstOrDefault(r => r.Target.Equals(row.Name, StringComparison.OrdinalIgnoreCase));
                row.Complete(report?.Status);
            }

            await LoadAsync();

            foreach (var row in rows)
                row.Release();
            cancellation.Dispose();
        }
    }

    private sealed record Snapshot(
        MergedConfiguration Configuration,
        List<(ConfigItem<PackageSource> Item, FetchedPackageInfo? Fetched)> Sources,
        List<(ConfigItem<Deployment> Item, DeploymentInfo? Info)> Deployments);
}
