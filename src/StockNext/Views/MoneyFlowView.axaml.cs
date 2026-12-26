using Avalonia.Controls;
using StockNext.ViewModels.Pages;
using TKCode.Arc;

namespace StockNext.Views;

public partial class MoneyFlowView : UserControl
{
    public MoneyFlowView()
    {
        InitializeComponent();
        SectorGrid.CellClick += OnSectorClick;
    }

    private MoneyFlowViewModel? Vm => DataContext as MoneyFlowViewModel;

    private void OnSectorClick(object? sender, DataGridCellEventArgs e)
        => Vm?.OpenSector((e.Row as DataGridRow)?.Key ?? e.RowKey?.ToString());
}
