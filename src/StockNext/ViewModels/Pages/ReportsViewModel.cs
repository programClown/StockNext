using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StockNext.Data.Services;
using StockNext.Services;
using StockNext.Storage;
using StockNext.Storage.Models;

namespace StockNext.ViewModels.Pages;

/// <summary>报告中心：生成市场复盘，按类型 / 关键词筛选历史报告，查看 / 导出 / 删除 / 清空全部。</summary>
public partial class ReportsViewModel : ObservableObject
{
    private readonly ReportService _reports;
    private readonly IStockDataService _data;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private List<ReportRecord> _allRecords = [];
    private bool _loaded;
    private int _contentVersion;

    public ReportsViewModel(ReportService reports, IStockDataService data)
    {
        _reports = reports;
        _data = data;
        // 报告可能由后台线程（命令行 --report、后台任务）生成，集合更新统一切回 UI 线程。
        _reports.Changed += (_, _) =>
        {
            if (Dispatcher.UIThread.CheckAccess())
                _ = LoadListAsync();
            else
                Dispatcher.UIThread.Post(() => _ = LoadListAsync());
        };
    }

    public ObservableCollection<ReportRow> Reports { get; } = [];

    [ObservableProperty] private ReportRow? _selectedReport;
    [ObservableProperty] private string _markdownText = string.Empty;
    [ObservableProperty] private string _statusText = "选择左侧报告查看内容，或生成一份新的市场复盘。";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _hasSelection;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private string _kindFilter = "all";
    [ObservableProperty] private string _countText = "0 / 0 份";
    [ObservableProperty] private string _emptyTitle = "还没有报告";
    [ObservableProperty] private string _emptyDescription = "生成第一份市场复盘，或在选股 / 产业链 / 财报研读 / 海龟法则 / 个股档案页面生成报告后，报告会保存在 SQLite 并导出为 Markdown。";
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private bool _canDeleteAll;
    [ObservableProperty] private bool _isDeleteAllDialogOpen;
    [ObservableProperty] private string _deleteAllConfirmText = string.Empty;
    [ObservableProperty] private string _selectedTitleText = "未选择报告";
    [ObservableProperty] private string _selectedMetaText = string.Empty;

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        if (!_loaded)
        {
            _loaded = true;
        }

        // 每次进入都刷新一次：其他页面可能刚生成过报告。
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
            SelectReport(record.Id);
            ToastService.Success("市场复盘已生成", record.Title);
        }
        catch (Exception ex)
        {
            StatusText = $"生成失败：{ex.Message}";
            ToastService.Error("生成市场复盘失败", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void SelectReport(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;
        var row = Reports.FirstOrDefault(r => r.Id == id);
        if (row is not null)
            SelectedReport = row;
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
            ToastService.Success("报告已导出", path);
        }
        catch (Exception ex)
        {
            StatusText = $"导出失败：{ex.Message}";
            ToastService.Error("导出报告失败", ex.Message);
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(string? id)
    {
        var targetId = id ?? SelectedReport?.Id;
        if (string.IsNullOrWhiteSpace(targetId))
            return;

        try
        {
            var title = Reports.FirstOrDefault(r => r.Id == targetId)?.Title ?? "报告";
            await _reports.DeleteAsync(targetId).ConfigureAwait(true);
            await LoadListAsync().ConfigureAwait(true);
            StatusText = $"已删除：{title}（数据库记录与导出的 Markdown 文件均已清理）";
            ToastService.Success("报告已删除", title);
        }
        catch (Exception ex)
        {
            StatusText = $"删除失败：{ex.Message}";
            ToastService.Error("删除报告失败", ex.Message);
        }
    }

    /// <summary>全部删除：先弹出确认对话框，确认后清空数据库报告与 reports 目录里的 Markdown。</summary>
    [RelayCommand]
    private void RequestDeleteAll()
    {
        if (_allRecords.Count == 0)
            return;
        DeleteAllConfirmText = $"将删除全部 {_allRecords.Count} 份报告，并清理数据目录 reports 中的 Markdown 导出文件。此操作不可撤销。";
        IsDeleteAllDialogOpen = true;
    }

    [RelayCommand]
    private async Task ConfirmDeleteAllAsync()
    {
        IsDeleteAllDialogOpen = false;
        if (_allRecords.Count == 0)
            return;

        try
        {
            IsBusy = true;
            var removed = await _reports.DeleteAllAsync().ConfigureAwait(true);
            SelectedReport = null;
            await LoadListAsync().ConfigureAwait(true);
            StatusText = $"已清空全部报告：{removed} 份记录及其 Markdown 导出文件。";
            ToastService.Success("已清空全部报告", $"删除 {removed} 份报告");
        }
        catch (Exception ex)
        {
            StatusText = $"清空失败：{ex.Message}";
            ToastService.Error("清空报告失败", ex.Message);
        }
        finally
        {
            IsBusy = false;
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
            ToastService.Info("已打开报告目录", StoragePaths.Reports);
        }
        catch (Exception ex)
        {
            StatusText = $"打开目录失败：{ex.Message}";
            ToastService.Error("打开报告目录失败", ex.Message);
        }
    }

    [RelayCommand]
    private void ClearFilters()
    {
        KindFilter = "all";
        SearchText = string.Empty;
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnKindFilterChanged(string value) => ApplyFilter();

    private async Task LoadListAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(true);
        try
        {
            _allRecords = await _reports.ListAsync(ct).ConfigureAwait(true);
            ApplyFilter();
        }
        catch (Exception ex)
        {
            StatusText = $"读取报告列表失败：{ex.Message}";
        }
        finally
        {
            _gate.Release();
        }
    }

    private void ApplyFilter()
    {
        var selectedId = SelectedReport?.Id;
        IEnumerable<ReportRecord> query = _allRecords;
        if (KindFilter != "all")
            query = query.Where(r => r.Kind == KindFilter);
        var search = (SearchText ?? string.Empty).Trim();
        if (search.Length > 0)
        {
            query = query.Where(r =>
                r.Title.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                r.Summary.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        var rows = query.Select(r => new ReportRow(r)).ToList();
        Reports.Clear();
        foreach (var row in rows)
            Reports.Add(row);

        CountText = $"{Reports.Count} / {_allRecords.Count} 份";
        CanDeleteAll = _allRecords.Count > 0;
        IsEmpty = Reports.Count == 0;
        if (_allRecords.Count == 0)
        {
            EmptyTitle = "还没有报告";
            EmptyDescription = "生成第一份市场复盘，或在选股 / 产业链 / 财报研读 / 海龟法则 / 个股档案页面生成报告后，报告会保存在 SQLite 并导出为 Markdown。";
        }
        else if (Reports.Count == 0)
        {
            EmptyTitle = "没有符合条件的报告";
            EmptyDescription = "换一个类型或搜索关键词试试，或点「重置筛选」。";
        }

        if (rows.Count == 0)
        {
            SelectedReport = null;
            return;
        }

        SelectedReport = rows.FirstOrDefault(r => r.Id == selectedId) ?? rows[0];
    }

    partial void OnSelectedReportChanged(ReportRow? value)
    {
        if (value is null)
        {
            HasSelection = false;
            MarkdownText = string.Empty;
            SelectedTitleText = "未选择报告";
            SelectedMetaText = string.Empty;
            return;
        }

        HasSelection = true;
        SelectedTitleText = value.Title;
        SelectedMetaText = $"{value.KindText} · {value.CreatedText}";
        _ = LoadContentAsync(value.Id);
    }

    private async Task LoadContentAsync(string id, CancellationToken ct = default)
    {
        var version = ++_contentVersion;
        try
        {
            var record = await _reports.GetAsync(id, ct).ConfigureAwait(true);
            if (record is null || version != _contentVersion)
                return;
            MarkdownText = record.Markdown;
            StatusText = $"{record.Title} · {record.CreatedAt:yyyy-MM-dd HH:mm}";
        }
        catch (Exception ex)
        {
            if (version == _contentVersion)
                StatusText = $"读取报告正文失败：{ex.Message}";
        }
    }
}
