using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ServicesChecker.Domain.Entities;
using ServicesChecker.UI.Resources;

namespace ServicesChecker.UI.ViewModels;

public partial class PackageSourceItemViewModel : PackageItemViewModel
{
    [ObservableProperty]
    private string _location = string.Empty;

    public PackageSourceItemViewModel(string name, Func<PackageSourceItemViewModel, Task> fetch)
        : base(name)
    {
        FetchCommand = new AsyncRelayCommand(() => fetch(this), () => CanAct);
    }

    public IAsyncRelayCommand FetchCommand { get; }

    internal void Update(ConfigItem<PackageSource> item, FetchedPackageInfo? fetched)
    {
        OriginText = OriginTexts.For(item.Origin);
        Location = item.Item.Source;

        if (fetched?.FetchedAt is not { } fetchedAt)
        {
            FetchedVersion = Strings.PackagesNoValue;
            SetStateText(Strings.PackagesNotFetched);
            return;
        }

        FetchedVersion = fetched.Version ?? Strings.PackagesNoValue;
        SetStateText(fetched.FolderExists
            ? string.Format(CultureInfo.CurrentCulture, Strings.PackagesFetchedAt,
                fetchedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))
            : Strings.PackagesFolderMissing);
    }

    protected override void OnAvailabilityChanged()
    {
        base.OnAvailabilityChanged();
        FetchCommand.NotifyCanExecuteChanged();
    }
}
