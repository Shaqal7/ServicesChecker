using Avalonia.Controls;
using Avalonia.Threading;
using ServicesChecker.UI.ViewModels;

namespace ServicesChecker.UI.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        Closing += OnClosing;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_viewModel is not null)
            _viewModel.CloseRequested -= OnCloseRequested;
        _viewModel = DataContext as MainWindowViewModel;
        if (_viewModel is not null)
            _viewModel.CloseRequested += OnCloseRequested;
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
            return;

        // Ending the process now could leave services stopped and files partly copied.
        if (!viewModel.RequestClose())
        {
            e.Cancel = true;
            return;
        }

        viewModel.Cleanup();
    }

    // Posted: the request comes from inside the operation that is just ending.
    private void OnCloseRequested(object? sender, EventArgs e) => Dispatcher.UIThread.Post(Close);
}
