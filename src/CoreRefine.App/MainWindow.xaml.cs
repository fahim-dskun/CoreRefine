using System.Windows;
using CoreRefine.App.ViewModels;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace CoreRefine.App;

public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = _viewModel;
        InitializeComponent();
        FitToWorkArea();
        SystemThemeWatcher.Watch(this);
        Loaded += OnLoaded;
    }

    private void FitToWorkArea()
    {
        var workArea = SystemParameters.WorkArea;
        if (workArea.Width > 0 && Width > workArea.Width - 24)
            Width = Math.Max(MinWidth, workArea.Width - 24);
        if (workArea.Height > 0 && Height > workArea.Height - 24)
            Height = Math.Max(MinHeight, workArea.Height - 24);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await _viewModel.InitializeAsync();
    }
}
