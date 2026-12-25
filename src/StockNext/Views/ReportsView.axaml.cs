using Avalonia.Controls;
using StockNext.ViewModels.Pages;
using TKCode.Arc;

namespace StockNext.Views;

public partial class ReportsView : UserControl
{
    public ReportsView() => InitializeComponent();

    private void OnDeleteAllDialogClosed(object? sender, OverlayClosedEventArgs e)
    {
        if (e.Result is true && DataContext is ReportsViewModel vm)
            _ = vm.ConfirmDeleteAllCommand.ExecuteAsync(null);
    }
}
