using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using StockNext.ViewModels;
using TKCode.Arc;

namespace StockNext.Views;

public partial class MainWindow : ArcWindow
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = App.Services.GetRequiredService<MainViewModel>();
    }
}
