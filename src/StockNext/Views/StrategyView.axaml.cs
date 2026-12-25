using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using StockNext.ViewModels.Pages;
using TKCode.Arc;

namespace StockNext.Views;

public partial class StrategyView : UserControl
{
    private StrategyViewModel? _viewModel;
    private bool _fitted;
    private bool _fullFitted;

    public StrategyView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Canvas.SizeChanged += OnCanvasSizeChanged;
        FullCanvas.SizeChanged += OnFullCanvasSizeChanged;
    }

    private void OnCanvasSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        // 页面初次创建时是隐藏的，AutoFit 按 0 尺寸算出了过小的缩放；
        // 画布第一次拿到真实视口后按实际尺寸重新适配一次。
        if (_fitted || e.NewSize.Width < 120 || e.NewSize.Height < 120)
            return;

        _fitted = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (Canvas.FitCommand.CanExecute(null))
                Canvas.FitCommand.Execute(null);
        }, DispatcherPriority.Background);
    }

    private void OnFullCanvasSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        // 全屏画布打开后第一次拿到真实尺寸时重新适配。
        if (_fullFitted || !FullCanvas.IsVisible || e.NewSize.Width < 120 || e.NewSize.Height < 120)
            return;

        _fullFitted = true;
        Dispatcher.UIThread.Post(FitFullCanvas, DispatcherPriority.Background);
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not StrategyViewModel viewModel || ReferenceEquals(viewModel, _viewModel))
            return;

        _viewModel = viewModel;
        Canvas.Graph = viewModel.Graph;
        Canvas.SelectionChanged += OnSelectionChanged;
        Canvas.GraphEdited += OnGraphEdited;
        FullCanvas.SelectionChanged += OnSelectionChanged;
        FullCanvas.GraphEdited += OnGraphEdited;
    }

    private void OnFullScreenClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is null)
            return;

        _fullFitted = false;
        FullCanvas.Graph = _viewModel.Graph;
        CanvasDrawer.IsOpen = true;
        Dispatcher.UIThread.Post(FitFullCanvas, DispatcherPriority.Background);
    }

    private void OnExitFullScreenClick(object? sender, RoutedEventArgs e)
        => CanvasDrawer.IsOpen = false;

    private void OnCanvasDrawerOpened(object? sender, EventArgs e)
    {
        _fullFitted = false;
        Dispatcher.UIThread.Post(FitFullCanvas, DispatcherPriority.Background);
    }

    private void OnCanvasDrawerClosed(object? sender, OverlayClosedEventArgs e)
    {
    }

    private void FitFullCanvas()
    {
        if (FullCanvas.Graph is null)
            return;
        if (FullCanvas.FitCommand.CanExecute(null))
            FullCanvas.FitCommand.Execute(null);
    }

    private void OnSelectionChanged(object? sender, WorkflowSelectionChangedEventArgs e)
        => _viewModel?.OnSelectionChanged(e.Added);

    private void OnGraphEdited(object? sender, WorkflowEditEventArgs e)
        => _viewModel?.OnGraphEdited();
}
