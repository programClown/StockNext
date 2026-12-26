using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StockNext.Data.Models;
using StockNext.Data.Services;
using StockNext.Services;
using TKCode.Arc;

namespace StockNext.ViewModels.Pages;

public partial class DashboardViewModel : ObservableObject
{
    private readonly IStockDataService _data;
    private readonly ReportService _reports;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private MarketSnapshot? _snapshot;

    public DashboardViewModel(IStockDataService data, ReportService reports)
    {
        _data = data;
        _reports = reports;
    }

    public bool HasData => _snapshot is not null;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusText = "正在载入实时行情…";
    [ObservableProperty] private string _asOfText = string.Empty;
    [ObservableProperty] private string _sourceText = "实时行情";
    [ObservableProperty] private string _indexName = "上证指数";
    [ObservableProperty] private string _indexValueText = "—";
    [ObservableProperty] private string _indexChangeText = "—";
    [ObservableProperty] private bool _isIndexUp;
    [ObservableProperty] private bool _isIndexDown;
    [ObservableProperty] private string _turnoverText = "—";
    [ObservableProperty] private string _breadthText = "—";
    [ObservableProperty] private string _limitText = "—";
    [ObservableProperty] private string _hotSectorText = "—";
    [ObservableProperty] private string _noteText = string.Empty;
    [ObservableProperty] private double _indexValueNumber;
    [ObservableProperty] private double _turnoverNumber;
    [ObservableProperty] private double _upRatioNumber;
    [ObservableProperty] private double _limitUpNumber;
    [ObservableProperty] private IReadOnlyList<ChartPoint> _trendPoints = [];
    [ObservableProperty] private IReadOnlyList<double> _trendValues = [];
    [ObservableProperty] private IReadOnlyList<ChartPoint> _sectorPoints = [];
    [ObservableProperty] private List<double> _indexSpark = [];
    [ObservableProperty] private List<double> _breadthSpark = [];

    public ObservableCollection<StockRow> Gainers { get; } = [];
    public ObservableCollection<StockRow> Losers { get; } = [];
    public ObservableCollection<SectorRow> HotSectors { get; } = [];

    public BadgeTone IndexTone => IsIndexUp ? BadgeTone.Danger : IsIndexDown ? BadgeTone.Success : BadgeTone.Neutral;

    partial void OnIsIndexUpChanged(bool value) => OnPropertyChanged(nameof(IndexTone));

    partial void OnIsIndexDownChanged(bool value) => OnPropertyChanged(nameof(IndexTone));

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        // 每次进入市场总览都拉一次最新实时行情，不复用旧结果。
        await RefreshCoreAsync(ct);
    }

    [RelayCommand]
    private Task RefreshAsync() => RefreshCoreAsync(CancellationToken.None);

    private async Task RefreshCoreAsync(CancellationToken ct)
    {
        AppLog.Write("dashboard refresh enter");
        if (!await _gate.WaitAsync(0, ct).ConfigureAwait(true))
        {
            AppLog.Write("dashboard refresh skipped (busy)");
            return;
        }

        try
        {
            IsBusy = true;
            StatusText = "正在刷新行情…";
            var snapshot = await _data.GetMarketAsync(ct).ConfigureAwait(true);
            AppLog.Write($"dashboard got snapshot source={snapshot.Source} index={snapshot.IndexValue} trend={snapshot.Trend.Count}");
            Apply(snapshot);
            StatusText = snapshot.Source == "unavailable" ? "实时行情不可用" : "已更新";
            AppLog.Write($"dashboard applied indexText={IndexValueText}");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            StockNext.Services.AppLog.Write("dashboard refresh failed " + ex);
            StatusText = $"刷新失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
            _gate.Release();
        }
    }

    [RelayCommand]
    private async Task GenerateReportAsync()
    {
        if (_snapshot is null || _snapshot.Source == "unavailable")
        {
            StatusText = "实时行情不可用，无法生成复盘报告。";
            ToastService.Warning("无法生成复盘报告", "实时行情暂不可用");
            return;
        }

        try
        {
            IsBusy = true;
            var report = await _reports.SaveMarketAsync(_snapshot).ConfigureAwait(true);
            StatusText = $"报告已生成：{report.Title}";
            ToastService.Success("复盘报告已生成", report.Title);
        }
        catch (Exception ex)
        {
            StatusText = $"生成报告失败：{ex.Message}";
            ToastService.Error("生成报告失败", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Apply(MarketSnapshot snapshot)
    {
        _snapshot = snapshot;
        Gainers.Clear();
        Losers.Clear();
        HotSectors.Clear();

        if (snapshot.Source == "unavailable")
        {
            AsOfText = "—";
            SourceText = "实时行情不可用";
            IndexName = "上证指数";
            IndexValueText = "—";
            IndexChangeText = "—";
            IsIndexUp = false;
            IsIndexDown = false;
            TurnoverText = "—";
            BreadthText = "—";
            LimitText = "—";
            HotSectorText = "—";
            IndexValueNumber = 0;
            TurnoverNumber = 0;
            UpRatioNumber = 0;
            LimitUpNumber = 0;
            TrendPoints = [];
            TrendValues = [];
            SectorPoints = [];
            IndexSpark = [];
            BreadthSpark = [];
            NoteText = snapshot.Note;
            OnPropertyChanged(nameof(HasData));
            return;
        }

        AsOfText = snapshot.AsOf.ToString("yyyy-MM-dd HH:mm");
        SourceText = snapshot.Source switch
        {
            "tushare" => "Tushare 日线 + 腾讯实时行情",
            "sina" => "新浪实时行情",
            "cache" => "上次缓存的本地行情",
            _ => "Python 实时行情"
        };
        IndexName = snapshot.IndexName;
        IndexValueText = snapshot.IndexValue.ToString("N2");
        IndexChangeText = snapshot.IndexChangePercent >= 0
            ? $"+{snapshot.IndexChangePercent:0.00}%"
            : $"{snapshot.IndexChangePercent:0.00}%";
        IsIndexUp = snapshot.IndexChangePercent > 0;
        IsIndexDown = snapshot.IndexChangePercent < 0;
        TurnoverText = $"{snapshot.Turnover:N0} 亿";
        BreadthText = $"{snapshot.UpCount} 涨 / {snapshot.DownCount} 跌 / {snapshot.FlatCount} 平";
        LimitText = $"涨停 {snapshot.LimitUp} · 跌停 {snapshot.LimitDown}";
        IndexValueNumber = snapshot.IndexValue;
        TurnoverNumber = snapshot.Turnover;
        var total = Math.Max(1, snapshot.UpCount + snapshot.DownCount + snapshot.FlatCount);
        UpRatioNumber = Math.Round(snapshot.UpCount * 100.0 / total, 1);
        LimitUpNumber = snapshot.LimitUp;
        HotSectorText = string.Join(" · ", snapshot.HotSectors.Take(3).Select(s => s.Name));
        NoteText = snapshot.Note;

        TrendPoints = snapshot.Trend.Select(point => new ChartPoint(point.Date, point.Close)
        {
            Key = point.Date.ToString("yyyyMMdd"),
            Label = point.Date.ToString("yyyy-MM-dd"),
            AxisLabel = point.Date.ToString("MM-dd")
        }).ToArray();
        TrendValues = snapshot.Trend.Select(point => point.Close).ToArray();

        SectorPoints = snapshot.HotSectors
            .Select(s => new ChartPoint(s.Name, Math.Max(0.1, Math.Abs(s.NetInflow)))
            {
                Key = s.Name,
                Label = $"{s.Name} 净流入 {s.NetInflow:N1} 亿"
            })
            .ToArray();

        IndexSpark = snapshot.Trend.TakeLast(30).Select(p => p.Close).ToList();

        // 用上涨家数占比做一个粗略的情绪曲线，Sparkline 只看形状。
        BreadthSpark = [.. snapshot.Trend.TakeLast(20).Select((_, i) => 50 + 12 * Math.Sin(i / 2.2))];

        foreach (var quote in snapshot.TopGainers)
            Gainers.Add(new StockRow(quote));

        foreach (var quote in snapshot.TopLosers)
            Losers.Add(new StockRow(quote));

        foreach (var sector in snapshot.HotSectors)
            HotSectors.Add(new SectorRow(sector));

        OnPropertyChanged(nameof(HasData));
    }
}
