using Avalonia.Controls;
using StockNext.ViewModels.Pages;
using TKCode.Arc;

namespace StockNext.Views;

public partial class ProfileView : UserControl
{
    public ProfileView()
    {
        InitializeComponent();
        StreakGrid.CellClick += OnStreakClick;
        FlatGrid.CellClick += OnFlatClick;
        LowBaseGrid.CellClick += OnLowBaseClick;
    }

    private ProfileViewModel? Vm => DataContext as ProfileViewModel;

    private void OnStreakClick(object? sender, DataGridCellEventArgs e)
        => Vm?.SelectStreakChart(KeyOf(e));

    private void OnFlatClick(object? sender, DataGridCellEventArgs e)
        => Vm?.SelectFlatChart(KeyOf(e));

    private void OnLowBaseClick(object? sender, DataGridCellEventArgs e)
        => Vm?.SelectLowBaseChart(KeyOf(e));

    private static string? KeyOf(DataGridCellEventArgs e)
        => (e.Row as DataGridRow)?.Key ?? e.RowKey?.ToString();
}
