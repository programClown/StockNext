using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StockNext.Data.Services;
using StockNext.Services;
using StockNext.Storage;

namespace StockNext.ViewModels.Pages;

/// <summary>报告页：生成市场复盘，浏览 / 导出 / 删除历史报告，右侧用 Arc Markdown 渲染正文。</summary>
public partial class ReportsViewModel : ObservableObject
{
    private readonly ReportService _reports;
    private readonly IStockDataService _data;
    private bool _loaded;

    public ReportsViewModel(ReportService reports, IStockDataService data)
    {
        _reports = reports;
        _data = data;
        _reports.Changed += (_, _) => _ = LoadListAsync();
    }

    public ObservableCollection<ReportRow> Reports { get; } = [];

    [ObservableProperty] private ReportRow? _selectedReport;
    [ObservableProperty] private string _markdownText = string.Empty;
    [ObservableProperty] private string _statusText = "选择左侧报告查看内容，或生成一份新的市场复盘。";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _hasSelection;

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        if (_loaded)
            return;
        _loaded = true;
        await LoadListAsync(ct).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task GenerateMarketReportAsync()
    {
        try
        {
            IsBusy = true;
            StatusText = "正在生成市场复盘…";
            var snapshot = await _data.GetMarketAsync().ConfigureAwait(true);
            var record = await _reports.SaveMarketAsync(snapshot).ConfigureAwait(true);
            StatusText = $"已生成：{record.Title}";
            await LoadListAsync().ConfigureAwait(true);
            await SelectReportAsync(record.Id).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusText = $"生成失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task SelectReportAsync(string? id)
    {
        var row = Reports.FirstOrDefault(r => r.Id == id);
        if (row is not null)
            SelectedReport = row;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        if (SelectedReport is null)
            return;

        try
        {
            var record = await _reports.GetAsync(SelectedReport.Id).ConfigureAwait(true);
            if (record is null)
                return;
            var path = await _reports.ExportAsync(record).ConfigureAwait(true);
            StatusText = $"已导出：{path}";
        }
        catch (Exception ex)
        {
            StatusText = $"导出失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (SelectedReport is null)
            return;

        try
        {
            await _reports.DeleteAsync(SelectedReport.Id).ConfigureAwait(true);
            SelectedReport = null;
            MarkdownText = string.Empty;
            HasSelection = false;
            StatusText = "报告已删除。";
        }
        catch (Exception ex)
        {
            StatusText = $"删除失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private void OpenFolder()
    {
        try
        {
            StoragePaths.Ensure();
            Process.Start(new ProcessStartInfo
            {
                FileName = StoragePaths.Reports,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            StatusText = $"打开目录失败：{ex.Message}";
        }
    }

    private async Task LoadListAsync(CancellationToken ct = default)
    {
        var selectedId = SelectedReport?.Id;
        Reports.Clear();
        foreach (var record in await _reports.ListAsync(ct).ConfigureAwait(true))
            Reports.Add(new ReportRow(record));

        if (Reports.Count > 0)
        {
            SelectedReport = Reports.FirstOrDefault(r => r.Id == selectedId) ?? Reports[0];
        }
    }

    partial void OnSelectedReportChanged(ReportRow? value)
    {
        foreach (var row in Reports)
            row.IsSelected = ReferenceEquals(row, value);

        if (value is null)
        {
            HasSelection = false;
            MarkdownText = string.Empty;
            return;
        }

        HasSelection = true;
        _ = LoadContentAsync(value.Id);
    }

    private async Task LoadContentAsync(string id, CancellationToken ct = default)
    {
        var record = await _reports.GetAsync(id, ct).ConfigureAwait(true);
        if (record is null)
            return;
        MarkdownText = record.Markdown;
        StatusText = $"{record.Title} · {record.CreatedAt:yyyy-MM-dd HH:mm}";
    }
}
