using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StockNext.Data.Models;
using StockNext.Data.Serialization;
using StockNext.Data.Services;
using StockNext.Services;
using TKCode.Arc;

namespace StockNext.ViewModels.Pages;

/// <summary>横向资金流条形图的一行（板块或个股）。</summary>
public sealed class FlowBarRow
{
    public string Name { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string AmountText { get; init; } = string.Empty;
    public double Width { get; init; }
    public bool IsInflow { get; init; }
}

/// <summary>资讯条目（带原文链接与可选引用理由）。</summary>
public sealed class NewsRow
{
    public NewsRow(NewsItem item, string? reason = null)
    {
        Item = item;
        Reason = reason ?? string.Empty;
    }

    public NewsItem Item { get; }
    public string Title => Item.Title;
    public string Url => Item.Url;
    public string Source => string.IsNullOrWhiteSpace(Item.Source) ? "未知来源" : Item.Source;
    public string Summary => Item.Summary;
    public string SummaryText => string.IsNullOrWhiteSpace(Summary)
        ? string.Empty
        : Summary.Length <= 110 ? Summary : Summary[..110] + "…";
    public bool HasSummary => !string.IsNullOrWhiteSpace(Summary);
    public string Reason { get; }
    public bool HasReason => !string.IsNullOrWhiteSpace(Reason);
    public string TimeText => FormatTime(Item.PublishedAt);
    public string SourceTimeText => $"{Source} · {TimeText}";
    public string Category => Item.Category;
    public string CategoryText => Item.Category switch
    {
        "policy" => "宏观政策",
        "sector" => string.IsNullOrWhiteSpace(Item.Sector) ? "板块" : $"板块 · {Item.Sector}",
        _ => "市场"
    };
    public BadgeTone CategoryTone => Item.Category switch
    {
        "policy" => BadgeTone.Warning,
        "sector" => BadgeTone.Info,
        _ => BadgeTone.Neutral
    };

    private static string FormatTime(string text)
        => DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)
            : text;
}

/// <summary>
/// 资金流向：交易日盘中定时刷新板块 / 个股资金流（流入红、流出绿），点击板块查看资金流前 N 名企业；
/// 并结合过去一周（含今天）的舆论与宏观政策生成分析，重点出处可跳转原文链接。
/// </summary>
public partial class MoneyFlowViewModel : ObservableObject
{
    private const int RefreshIntervalSeconds = 60;
    private const double OverviewBarMaxWidth = 245;
    private const double DetailBarMaxWidth = 245;
    private const int NewsDays = 7;
    private const int AiNewsLimit = 40;

    private readonly IStockDataService _data;
    private readonly IAiStrategyService _ai;
    private readonly DispatcherTimer _timer;
    private FundFlowSnapshot? _snapshot;
    private MarketNewsResult? _news;
    private List<FundFlowStock> _stocks = [];
    private readonly List<NewsRow> _allNews = [];
    private bool _isActive;
    private bool _analysisAutoStarted;
    private int _refreshVersion;
    private int _analysisVersion;

    public MoneyFlowViewModel(IStockDataService data, IAiStrategyService ai)
    {
        _data = data;
        _ai = ai;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(RefreshIntervalSeconds) };
        _timer.Tick += async (_, _) => await OnTimerTickAsync();
    }

    public ObservableCollection<FlowBarRow> TopInflowBars { get; } = [];
    public ObservableCollection<FlowBarRow> TopOutflowBars { get; } = [];
    public ObservableCollection<DataGridRow> SectorGridRows { get; } = [];
    public ObservableCollection<FlowBarRow> SectorInflowBars { get; } = [];
    public ObservableCollection<FlowBarRow> SectorOutflowBars { get; } = [];
    public ObservableCollection<DataGridRow> SectorStockRows { get; } = [];
    public ObservableCollection<NewsRow> Citations { get; } = [];
    public ObservableCollection<NewsRow> FilteredNews { get; } = [];

    public IReadOnlyList<string> TopNOptions { get; } = ["10", "20", "30", "50"];

    // ---------------- 页面状态 / 头部 ----------------
    [ObservableProperty] private string _activeTab = "flow";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isNewsBusy;
    [ObservableProperty] private bool _isAnalyzing;
    [ObservableProperty] private bool _hasData;
    [ObservableProperty] private string _statusText = "进入页面后获取板块与个股资金流向。";
    [ObservableProperty] private string _sourceText = "资金流 · 实时";
    [ObservableProperty] private string _asOfText = string.Empty;
    [ObservableProperty] private string _refreshModeText = "交易时段每 60 秒自动刷新";
    [ObservableProperty] private bool _autoRefresh = true;
    [ObservableProperty] private bool _isTradingDay = true;

    // ---------------- 总览 ----------------
    [ObservableProperty] private string _inflowText = "—";
    [ObservableProperty] private string _outflowText = "—";
    [ObservableProperty] private string _netText = "—";
    [ObservableProperty] private string _mainNetText = "—";
    [ObservableProperty] private bool _isNetInflow = true;
    [ObservableProperty] private bool _isMainNetInflow = true;
    [ObservableProperty] private string _marketSummaryText = "—";
    [ObservableProperty] private bool _hasInflowBars;
    [ObservableProperty] private bool _hasOutflowBars;

    // ---------------- 板块详情 ----------------
    [ObservableProperty] private bool _isDetailView;
    [ObservableProperty] private string _selectedSectorName = string.Empty;
    [ObservableProperty] private string _sectorHeaderTitle = string.Empty;
    [ObservableProperty] private string _sectorChangeText = "—";
    [ObservableProperty] private string _sectorNetText = "—";
    [ObservableProperty] private string _sectorInflowText = "—";
    [ObservableProperty] private string _sectorOutflowText = "—";
    [ObservableProperty] private string _sectorMainNetText = "—";
    [ObservableProperty] private string _sectorRatioText = "—";
    [ObservableProperty] private string _sectorLeaderText = "—";
    [ObservableProperty] private string _sectorStockCountText = string.Empty;
    [ObservableProperty] private string _sectorDirectionText = string.Empty;
    [ObservableProperty] private BadgeTone _sectorDirectionTone = BadgeTone.Neutral;
    [ObservableProperty] private bool _isSectorNetInflow = true;
    [ObservableProperty] private bool _isSectorMainNetInflow = true;
    [ObservableProperty] private bool _isSectorChangeUp;
    [ObservableProperty] private bool _isSectorChangeDown;
    [ObservableProperty] private bool _isSectorChangeFlat;
    [ObservableProperty] private string _topNText = "20";
    [ObservableProperty] private bool _hasSectorInflowBars;
    [ObservableProperty] private bool _hasSectorOutflowBars;

    // ---------------- 舆论与宏观政策分析 ----------------
    [ObservableProperty] private bool _hasAnalysis;
    [ObservableProperty] private string _analysisScopeText = "全市场";
    [ObservableProperty] private string _analysisSourceText = string.Empty;
    [ObservableProperty] private string _analysisStatusText = "切换到本页会自动抓取过去一周资讯并分析，也可以点「重新分析」。";
    [ObservableProperty] private string _sentimentText = "—";
    [ObservableProperty] private BadgeTone _sentimentTone = BadgeTone.Neutral;
    [ObservableProperty] private string _sentimentSummary = string.Empty;
    [ObservableProperty] private string _macroPolicyText = string.Empty;
    [ObservableProperty] private string _marketFocusText = string.Empty;
    [ObservableProperty] private string _flowViewText = string.Empty;
    [ObservableProperty] private string _risksText = string.Empty;
    [ObservableProperty] private bool _hasCitations;
    [ObservableProperty] private string _newsFilter = "all";
    [ObservableProperty] private bool _hasNews;
    [ObservableProperty] private string _newsStatusText = "尚未抓取资讯。";
    [ObservableProperty] private string _newsWindowText = string.Empty;

    public bool IsFlowTab => ActiveTab == "flow";
    public bool IsAnalysisTab => ActiveTab == "analysis";
    public bool IsOverview => !IsDetailView;
    public bool HasSectorScope => !string.IsNullOrWhiteSpace(SelectedSectorName);
    public bool IsMarketScope => string.IsNullOrWhiteSpace(SelectedSectorName);

    partial void OnActiveTabChanged(string value)
    {
        OnPropertyChanged(nameof(IsFlowTab));
        OnPropertyChanged(nameof(IsAnalysisTab));
        if (value == "analysis" && !HasAnalysis && !IsAnalyzing && !_analysisAutoStarted)
        {
            _analysisAutoStarted = true;
            _ = AnalyzeAsync();
        }
    }

    partial void OnAutoRefreshChanged(bool value) => UpdateRefreshModeText();

    partial void OnTopNTextChanged(string value)
    {
        if (IsDetailView)
            RebuildSectorDetail();
    }

    partial void OnNewsFilterChanged(string value) => RebuildFilteredNews();

    partial void OnIsDetailViewChanged(bool value) => OnPropertyChanged(nameof(IsOverview));

    partial void OnSelectedSectorNameChanged(string value)
    {
        OnPropertyChanged(nameof(HasSectorScope));
        OnPropertyChanged(nameof(IsMarketScope));
    }

    // ------------------------------------------------------------------ 生命周期

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        _isActive = true;
        UpdateRefreshModeText();
        if (!_timer.IsEnabled)
            _timer.Start();

        if (!HasData)
            await RefreshCoreAsync(manual: false, ct).ConfigureAwait(true);
        else
            _ = RefreshCoreAsync(manual: false, CancellationToken.None);

        if (_allNews.Count == 0)
            _ = LoadNewsAsync(silent: true, CancellationToken.None);
    }

    /// <summary>离开页面时停止交易时段定时刷新。</summary>
    public void Deactivate()
    {
        _isActive = false;
        _timer.Stop();
    }

    private async Task OnTimerTickAsync()
    {
        if (!_isActive)
            return;
        UpdateRefreshModeText();
        if (!AutoRefresh || IsBusy || !IsTradingSessionNow())
            return;
        try
        {
            await RefreshCoreAsync(manual: false, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppLog.Write("moneyflow timer refresh failed " + ex);
        }
    }

    private bool IsTradingSessionNow()
    {
        var now = DateTime.Now;
        if (!IsTradingDay || now.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            return false;
        var time = now.TimeOfDay;
        return (time >= new TimeSpan(9, 15, 0) && time <= new TimeSpan(11, 35, 0))
               || (time >= new TimeSpan(12, 55, 0) && time <= new TimeSpan(15, 5, 0));
    }

    private void UpdateRefreshModeText()
    {
        if (!AutoRefresh)
            RefreshModeText = "自动刷新已关闭";
        else if (!IsTradingDay)
            RefreshModeText = "非交易日 · 已暂停自动刷新";
        else if (IsTradingSessionNow())
            RefreshModeText = $"交易时段 · 每 {RefreshIntervalSeconds} 秒自动刷新";
        else
            RefreshModeText = "非交易时段 · 交易时段自动刷新";
    }

    // ------------------------------------------------------------------ 资金流刷新

    [RelayCommand]
    private Task RefreshAsync() => RefreshCoreAsync(manual: true, CancellationToken.None);

    private async Task RefreshCoreAsync(bool manual, CancellationToken ct)
    {
        if (IsBusy)
            return;
        var version = ++_refreshVersion;
        try
        {
            IsBusy = true;
            if (manual)
                StatusText = "正在刷新资金流向…";
            var snapshot = await _data.GetFundFlowAsync(ct).ConfigureAwait(true);
            if (version != _refreshVersion)
                return;
            if (snapshot.Unavailable || snapshot.Sectors.Count == 0)
            {
                StatusText = string.IsNullOrWhiteSpace(snapshot.Note) ? "资金流向暂不可用。" : snapshot.Note;
                AsOfText = $"更新于 {DateTime.Now:HH:mm:ss}";
                UpdateRefreshModeText();
                if (manual)
                    ToastService.Warning("资金流向未更新", StatusText);
                return;
            }

            ApplySnapshot(snapshot);
            StatusText = "资金流向已更新";
            if (manual)
                ToastService.Success("资金流向已更新", $"{snapshot.Sectors.Count} 个板块 · {snapshot.StockCount} 只股票");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            StatusText = $"资金流向刷新失败：{ex.Message}";
            if (manual)
                ToastService.Error("资金流向刷新失败", ex.Message);
        }
        finally
        {
            if (version == _refreshVersion)
                IsBusy = false;
        }
    }

    private void ApplySnapshot(FundFlowSnapshot snapshot)
    {
        _snapshot = snapshot;
        _stocks = snapshot.Stocks;
        HasData = true;
        IsTradingDay = snapshot.IsTradingDay;

        InflowText = $"{snapshot.Inflow:N2} 亿";
        OutflowText = $"{snapshot.Outflow:N2} 亿";
        NetText = SignedYi(snapshot.Net);
        MainNetText = SignedYi(snapshot.MainNet);
        IsNetInflow = snapshot.Net >= 0;
        IsMainNetInflow = snapshot.MainNet >= 0;
        MarketSummaryText = $"{snapshot.StockCount} 只股票 · {snapshot.Sectors.Count} 个板块 · 交易日 {snapshot.TradeDate}";
        SourceText = string.IsNullOrWhiteSpace(snapshot.Note) ? "资金流" : snapshot.Note;
        AsOfText = string.IsNullOrWhiteSpace(snapshot.AsOf) ? $"更新于 {DateTime.Now:HH:mm:ss}" : $"数据时间 {snapshot.AsOf}";
        UpdateRefreshModeText();

        // 总览条形图：净流入前 10 / 净流出前 10
        var inflow = snapshot.Sectors.Where(s => s.Net > 0).OrderByDescending(s => s.Net).Take(10).ToList();
        var outflow = snapshot.Sectors.Where(s => s.Net < 0).OrderBy(s => s.Net).Take(10).ToList();
        var maxAbs = inflow.Concat(outflow).Select(s => Math.Abs(s.Net)).DefaultIfEmpty(1).Max();
        if (maxAbs <= 0)
            maxAbs = 1;
        TopInflowBars.Clear();
        foreach (var sector in inflow)
            TopInflowBars.Add(Bar(sector.Name, $"涨跌 {SignedPct(sector.ChangePercent)} · 流入 {sector.Inflow:N2} / 流出 {sector.Outflow:N2} 亿",
                SignedYi(sector.Net), Math.Abs(sector.Net) / maxAbs * OverviewBarMaxWidth, isInflow: true));
        TopOutflowBars.Clear();
        foreach (var sector in outflow)
            TopOutflowBars.Add(Bar(sector.Name, $"涨跌 {SignedPct(sector.ChangePercent)} · 流入 {sector.Inflow:N2} / 流出 {sector.Outflow:N2} 亿",
                SignedYi(sector.Net), Math.Abs(sector.Net) / maxAbs * OverviewBarMaxWidth, isInflow: false));
        HasInflowBars = TopInflowBars.Count > 0;
        HasOutflowBars = TopOutflowBars.Count > 0;

        SectorGridRows.Clear();
        foreach (var sector in snapshot.Sectors)
        {
            var leader = string.IsNullOrWhiteSpace(sector.LeaderName)
                ? "—"
                : $"{sector.LeaderName} {SignedPct(sector.LeaderChangePercent)}";
            SectorGridRows.Add(new DataGridRow(sector.Name)
            {
                { "sector", sector.Name },
                { "change", (decimal)sector.ChangePercent },
                { "net", (decimal)sector.Net },
                { "mainNet", (decimal)sector.MainNet },
                { "inflow", (decimal)sector.Inflow },
                { "outflow", (decimal)sector.Outflow },
                { "ratio", (decimal)sector.NetRatioPct },
                { "leader", leader },
                { "count", sector.StockCount }
            });
        }

        if (!string.IsNullOrWhiteSpace(SelectedSectorName))
        {
            if (snapshot.Sectors.Any(s => s.Name == SelectedSectorName))
                RebuildSectorDetail();
            else
                CloseSector();
        }
    }

    // ------------------------------------------------------------------ 板块详情

    /// <summary>由 DataGrid 的 CellClick 调用：点击板块进入详情。</summary>
    public void OpenSector(string? name)
    {
        if (_snapshot is null || string.IsNullOrWhiteSpace(name))
            return;
        var sector = _snapshot.Sectors.FirstOrDefault(s => s.Name == name);
        if (sector is null)
            return;

        SelectedSectorName = sector.Name;
        IsDetailView = true;
        SectorHeaderTitle = sector.Name;
        RebuildSectorDetail();
    }

    [RelayCommand]
    private void CloseSector()
    {
        IsDetailView = false;
        SelectedSectorName = string.Empty;
    }

    private void RebuildSectorDetail()
    {
        if (_snapshot is null || string.IsNullOrWhiteSpace(SelectedSectorName))
            return;
        var sector = _snapshot.Sectors.FirstOrDefault(s => s.Name == SelectedSectorName);
        if (sector is null)
            return;

        var topN = int.TryParse(TopNText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Clamp(parsed, 5, 100)
            : 20;

        SectorHeaderTitle = sector.Name;
        SectorChangeText = SignedPct(sector.ChangePercent);
        IsSectorChangeUp = sector.ChangePercent > 0;
        IsSectorChangeDown = sector.ChangePercent < 0;
        IsSectorChangeFlat = !IsSectorChangeUp && !IsSectorChangeDown;
        SectorNetText = SignedYi(sector.Net);
        SectorInflowText = $"{sector.Inflow:N2} 亿";
        SectorOutflowText = $"{sector.Outflow:N2} 亿";
        SectorMainNetText = SignedYi(sector.MainNet);
        SectorRatioText = SignedPct(sector.NetRatioPct);
        SectorLeaderText = string.IsNullOrWhiteSpace(sector.LeaderName)
            ? "—"
            : $"{sector.LeaderName} {SignedPct(sector.LeaderChangePercent)}";
        SectorStockCountText = $"{sector.StockCount} 只成分股";
        IsSectorNetInflow = sector.Net >= 0;
        IsSectorMainNetInflow = sector.MainNet >= 0;
        SectorDirectionText = sector.Net >= 0 ? "净流入" : "净流出";
        SectorDirectionTone = sector.Net >= 0 ? BadgeTone.Danger : BadgeTone.Success;

        var members = _stocks.Where(s => s.Sector == sector.Name).ToList();
        var inflow = members.Where(s => s.Net > 0).OrderByDescending(s => s.Net).Take(topN).ToList();
        var outflow = members.Where(s => s.Net < 0).OrderBy(s => s.Net).Take(topN).ToList();
        var maxAbs = inflow.Concat(outflow).Select(s => Math.Abs(s.Net)).DefaultIfEmpty(1).Max();
        if (maxAbs <= 0)
            maxAbs = 1;

        SectorInflowBars.Clear();
        foreach (var stock in inflow)
            SectorInflowBars.Add(Bar(stock.Name, $"{stock.Code} · {stock.Price:N2} 元 · {SignedPct(stock.ChangePercent)} · 流入 {stock.Inflow:N2} / 流出 {stock.Outflow:N2} 亿",
                SignedYi(stock.Net), Math.Abs(stock.Net) / maxAbs * DetailBarMaxWidth, isInflow: true));
        SectorOutflowBars.Clear();
        foreach (var stock in outflow)
            SectorOutflowBars.Add(Bar(stock.Name, $"{stock.Code} · {stock.Price:N2} 元 · {SignedPct(stock.ChangePercent)} · 流入 {stock.Inflow:N2} / 流出 {stock.Outflow:N2} 亿",
                SignedYi(stock.Net), Math.Abs(stock.Net) / maxAbs * DetailBarMaxWidth, isInflow: false));
        HasSectorInflowBars = SectorInflowBars.Count > 0;
        HasSectorOutflowBars = SectorOutflowBars.Count > 0;

        SectorStockRows.Clear();
        foreach (var stock in members.OrderByDescending(s => s.Net))
        {
            SectorStockRows.Add(new DataGridRow(stock.Code)
            {
                { "code", stock.Code },
                { "name", stock.Name },
                { "price", (decimal)stock.Price },
                { "change", (decimal)stock.ChangePercent },
                { "inflow", (decimal)stock.Inflow },
                { "outflow", (decimal)stock.Outflow },
                { "net", (decimal)stock.Net },
                { "mainNet", (decimal)stock.MainNet },
                { "ratio", (decimal)stock.NetRatioPct }
            });
        }
    }

    private static FlowBarRow Bar(string name, string subtitle, string amount, double width, bool isInflow) => new()
    {
        Name = name,
        Subtitle = subtitle,
        AmountText = amount,
        Width = Math.Max(3, width),
        IsInflow = isInflow
    };

    // ------------------------------------------------------------------ 资讯抓取

    private List<string> FocusSectorNames()
    {
        var names = new List<string>();
        if (!string.IsNullOrWhiteSpace(SelectedSectorName))
            names.Add(SelectedSectorName);
        if (_snapshot is not null)
        {
            foreach (var sector in _snapshot.Sectors.Where(s => s.Net > 0).OrderByDescending(s => s.Net).Take(2))
                names.Add(sector.Name);
            foreach (var sector in _snapshot.Sectors.Where(s => s.Net < 0).OrderBy(s => s.Net).Take(2))
                names.Add(sector.Name);
        }

        return names.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).Take(4).ToList();
    }

    private readonly SemaphoreSlim _newsGate = new(1, 1);

    private async Task LoadNewsAsync(bool silent, CancellationToken ct)
    {
        await _newsGate.WaitAsync(ct).ConfigureAwait(true);
        try
        {
            IsNewsBusy = true;
            if (!silent)
                NewsStatusText = "正在抓取过去 7 天资讯…";
            var result = await _data.GetMarketNewsAsync(FocusSectorNames(), NewsDays, ct).ConfigureAwait(true);
            _news = result;
            _allNews.Clear();
            foreach (var item in result.Items)
                _allNews.Add(new NewsRow(item));
            string fetched;
            if (DateTime.TryParse(result.FetchedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                fetched = time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            else
                fetched = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            NewsWindowText = string.IsNullOrWhiteSpace(result.WindowStart)
                ? $"过去 {NewsDays} 天（含今天）"
                : $"过去 {NewsDays} 天：{result.WindowStart} ～ {result.WindowEnd}";
            NewsStatusText = _allNews.Count > 0
                ? $"{NewsWindowText} · 共 {_allNews.Count} 条 · 抓取于 {fetched}"
                : (string.IsNullOrWhiteSpace(result.Note) ? "未获取到资讯。" : result.Note);
            RebuildFilteredNews();
        }
        catch (Exception ex)
        {
            NewsStatusText = $"资讯抓取失败：{ex.Message}";
            if (!silent)
                ToastService.Warning("资讯抓取失败", ex.Message);
        }
        finally
        {
            IsNewsBusy = false;
            _newsGate.Release();
        }
    }

    private void RebuildFilteredNews()
    {
        FilteredNews.Clear();
        var filter = NewsFilter;
        foreach (var row in _allNews)
        {
            if (filter == "all" || row.Category == filter)
                FilteredNews.Add(row);
        }

        HasNews = FilteredNews.Count > 0;
    }

    // ------------------------------------------------------------------ 舆论与政策分析

    [RelayCommand]
    private Task AnalyzeAsync() => AnalyzeCoreAsync(CancellationToken.None);

    [RelayCommand]
    private async Task AnalyzeSectorAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedSectorName))
            return;
        _analysisAutoStarted = true;
        ActiveTab = "analysis";
        await AnalyzeCoreAsync(CancellationToken.None);
    }

    [RelayCommand]
    private async Task AnalyzeMarketAsync()
    {
        SelectedSectorName = string.Empty;
        IsDetailView = false;
        _analysisAutoStarted = true;
        ActiveTab = "analysis";
        await AnalyzeCoreAsync(CancellationToken.None);
    }

    private async Task AnalyzeCoreAsync(CancellationToken ct)
    {
        if (IsAnalyzing)
            return;
        var version = ++_analysisVersion;
        try
        {
            IsAnalyzing = true;
            _analysisAutoStarted = true;
            var sectorName = SelectedSectorName;
            AnalysisScopeText = string.IsNullOrWhiteSpace(sectorName) ? "全市场" : $"板块 · {sectorName}";
            AnalysisStatusText = "正在抓取过去一周资讯…";
            await LoadNewsAsync(silent: false, ct).ConfigureAwait(true);
            if (version != _analysisVersion)
                return;

            var newsForPrompt = SelectNewsForPrompt(_allNews);
            var prompt = BuildAnalysisPrompt(sectorName, newsForPrompt);
            AnalysisStatusText = _allNews.Count == 0
                ? $"未获取到资讯，正在基于资金流生成规则分析（{_ai.ProviderName}）…"
                : $"已抓取 {_allNews.Count} 条资讯，正在生成分析…";

            var chat = await _ai.ChatAsync(AnalysisSystemPrompt, prompt, ct).ConfigureAwait(true);
            if (version != _analysisVersion)
                return;

            FundFlowAnalysisRaw? parsed = null;
            if (chat.Ok)
            {
                var json = ExtractJson(chat.Text);
                if (json is not null)
                {
                    try
                    {
                        parsed = JsonSerializer.Deserialize(json, StockJsonContext.Default.FundFlowAnalysisRaw);
                    }
                    catch (JsonException)
                    {
                        parsed = null;
                    }
                }
            }

            if (parsed is not null && HasCoreAnalysis(parsed))
            {
                ApplyAiAnalysis(parsed, newsForPrompt);
                AnalysisSourceText = $"AI · {_ai.ProviderName}";
                AnalysisStatusText = $"分析完成 · {DateTime.Now:HH:mm} · 引用 {newsForPrompt.Count} 条资讯生成";
                ToastService.Success("舆论与政策分析完成", $"对象：{AnalysisScopeText}");
            }
            else
            {
                var fallback = BuildRuleAnalysis(sectorName, _allNews);
                ApplyRuleAnalysis(fallback);
                AnalysisSourceText = "本地规则";
                var reason = chat.Ok ? "AI 返回内容无法解析" : chat.Error;
                AnalysisStatusText = $"本地规则分析 · {reason}";
                if (_allNews.Count == 0)
                    AnalysisStatusText += " · 未获取到资讯";
                ToastService.Warning("已用本地规则生成分析", reason);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            AnalysisStatusText = $"分析失败：{ex.Message}";
            ToastService.Error("舆论与政策分析失败", ex.Message);
        }
        finally
        {
            if (version == _analysisVersion)
                IsAnalyzing = false;
        }
    }

    private static List<NewsRow> SelectNewsForPrompt(List<NewsRow> all)
    {
        var selected = new List<NewsRow>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(IEnumerable<NewsRow> rows, int limit)
        {
            var count = 0;
            foreach (var row in rows)
            {
                if (count >= limit || selected.Count >= AiNewsLimit)
                    break;
                if (!seen.Add(row.Url))
                    continue;
                selected.Add(row);
                count++;
            }
        }

        Add(all.Where(r => r.Category == "policy").OrderByDescending(r => r.Item.PublishedAt), 16);
        Add(all.Where(r => r.Category == "sector").OrderByDescending(r => r.Item.PublishedAt), 14);
        Add(all.Where(r => r.Category == "market").OrderByDescending(r => r.Item.PublishedAt), 14);
        return selected.OrderByDescending(r => r.Item.PublishedAt, StringComparer.Ordinal).ToList();
    }

    private string BuildAnalysisPrompt(string sectorName, List<NewsRow> news)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"分析对象：{(string.IsNullOrWhiteSpace(sectorName) ? "全市场" : $"板块「{sectorName}」")}");
        sb.AppendLine($"时间：{DateTime.Now:yyyy-MM-dd HH:mm}；舆论范围：过去 {NewsDays} 天（含今天）。");
        sb.AppendLine();
        sb.AppendLine("【资金流快照】");
        if (_snapshot is null)
        {
            sb.AppendLine("暂无资金流快照。");
        }
        else
        {
            sb.AppendLine($"交易日 {_snapshot.TradeDate}，{_snapshot.StockCount} 只股票，{_snapshot.Sectors.Count} 个板块；" +
                          $"全市场流入 {_snapshot.Inflow:N2} 亿，流出 {_snapshot.Outflow:N2} 亿，净额 {SignedYi(_snapshot.Net)}，主力净额 {SignedYi(_snapshot.MainNet)}。");
            var topIn = _snapshot.Sectors.Where(s => s.Net > 0).OrderByDescending(s => s.Net).Take(8).ToList();
            var topOut = _snapshot.Sectors.Where(s => s.Net < 0).OrderBy(s => s.Net).Take(8).ToList();
            sb.AppendLine("净流入居前板块：" + string.Join("；", topIn.Select(s =>
                $"{s.Name} 净{SignedYi(s.Net)}（涨跌{SignedPct(s.ChangePercent)}，主力{SignedYi(s.MainNet)}）")));
            sb.AppendLine("净流出居前板块：" + string.Join("；", topOut.Select(s =>
                $"{s.Name} 净{SignedYi(s.Net)}（涨跌{SignedPct(s.ChangePercent)}，主力{SignedYi(s.MainNet)}）")));
            if (!string.IsNullOrWhiteSpace(sectorName))
            {
                var sector = _snapshot.Sectors.FirstOrDefault(s => s.Name == sectorName);
                if (sector is not null)
                {
                    sb.AppendLine($"{sector.Name}：净{SignedYi(sector.Net)}，流入 {sector.Inflow:N2} 亿，流出 {sector.Outflow:N2} 亿，主力净额 {SignedYi(sector.MainNet)}，涨跌 {SignedPct(sector.ChangePercent)}，净占比 {SignedPct(sector.NetRatioPct)}，资金龙头 {sector.LeaderName}。");
                    var members = _stocks.Where(s => s.Sector == sector.Name).ToList();
                    sb.AppendLine("板块净流入前 5 个股：" + string.Join("；", members.Where(s => s.Net > 0).OrderByDescending(s => s.Net).Take(5)
                        .Select(s => $"{s.Name}({s.Code}) 净{SignedYi(s.Net)} 涨跌{SignedPct(s.ChangePercent)}")));
                    sb.AppendLine("板块净流出前 5 个股：" + string.Join("；", members.Where(s => s.Net < 0).OrderBy(s => s.Net).Take(5)
                        .Select(s => $"{s.Name}({s.Code}) 净{SignedYi(s.Net)} 涨跌{SignedPct(s.ChangePercent)}")));
                }
            }
        }

        sb.AppendLine();
        sb.AppendLine("【新闻列表（编号用于 citations）】");
        if (news.Count == 0)
            sb.AppendLine("（未获取到新闻）");
        for (var i = 0; i < news.Count; i++)
        {
            var row = news[i];
            var summary = row.Summary.Length > 120 ? row.Summary[..120] + "…" : row.Summary;
            sb.AppendLine($"[{i + 1}] {row.TimeText} | {row.Source} | {row.Title} | {summary} | {row.CategoryText}");
        }

        return sb.ToString();
    }

    private void ApplyAiAnalysis(FundFlowAnalysisRaw raw, List<NewsRow> news)
    {
        var sentiment = string.IsNullOrWhiteSpace(raw.Sentiment) ? "中性" : raw.Sentiment.Trim();
        if (sentiment.Contains("多", StringComparison.Ordinal))
        {
            SentimentText = "偏多";
            SentimentTone = BadgeTone.Danger;
        }
        else if (sentiment.Contains("空", StringComparison.Ordinal))
        {
            SentimentText = "偏空";
            SentimentTone = BadgeTone.Success;
        }
        else
        {
            SentimentText = "中性";
            SentimentTone = BadgeTone.Neutral;
        }

        SentimentSummary = raw.SentimentSummary.Trim();
        MacroPolicyText = raw.MacroPolicy.Trim();
        MarketFocusText = raw.MarketFocus.Trim();
        FlowViewText = raw.FlowView.Trim();
        RisksText = raw.Risks.Trim();

        Citations.Clear();
        var used = new HashSet<int>();
        foreach (var citation in raw.Citations ?? [])
        {
            var index = citation.News - 1;
            if (index < 0 || index >= news.Count || !used.Add(index))
                continue;
            var row = news[index];
            Citations.Add(new NewsRow(row.Item, string.IsNullOrWhiteSpace(citation.Reason) ? "重点出处" : citation.Reason.Trim()));
        }

        if (Citations.Count == 0)
        {
            foreach (var row in news.Where(r => r.Category == "policy").Take(3))
                Citations.Add(new NewsRow(row.Item, "宏观政策"));
            foreach (var row in news.Where(r => r.Category == "sector").Take(2))
                if (Citations.All(c => c.Url != row.Url))
                    Citations.Add(new NewsRow(row.Item, "板块资讯"));
        }

        HasCitations = Citations.Count > 0;
        HasAnalysis = true;
    }

    private void ApplyRuleAnalysis(RuleAnalysis analysis)
    {
        SentimentText = analysis.Sentiment;
        SentimentTone = analysis.Sentiment == "偏多" ? BadgeTone.Danger
            : analysis.Sentiment == "偏空" ? BadgeTone.Success : BadgeTone.Neutral;
        SentimentSummary = analysis.SentimentSummary;
        MacroPolicyText = analysis.MacroPolicy;
        MarketFocusText = analysis.MarketFocus;
        FlowViewText = analysis.FlowView;
        RisksText = analysis.Risks;
        Citations.Clear();
        foreach (var row in analysis.Citations)
            Citations.Add(row);
        HasCitations = Citations.Count > 0;
        HasAnalysis = true;
    }

    private static bool HasCoreAnalysis(FundFlowAnalysisRaw raw)
        => !string.IsNullOrWhiteSpace(raw.SentimentSummary) || !string.IsNullOrWhiteSpace(raw.MacroPolicy)
           || !string.IsNullOrWhiteSpace(raw.MarketFocus) || !string.IsNullOrWhiteSpace(raw.FlowView);

    private static string? ExtractJson(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : null;
    }

    private sealed class RuleAnalysis
    {
        public string Sentiment { get; init; } = "中性";
        public string SentimentSummary { get; init; } = string.Empty;
        public string MacroPolicy { get; init; } = string.Empty;
        public string MarketFocus { get; init; } = string.Empty;
        public string FlowView { get; init; } = string.Empty;
        public string Risks { get; init; } = string.Empty;
        public List<NewsRow> Citations { get; init; } = [];
    }

    private static readonly string[] PositiveWords =
        ["利好", "增长", "回升", "突破", "新高", "降准", "降息", "增持", "回购", "加仓", "净流入", "提振", "支持", "扩大", "稳增长", "复苏", "上涨", "走强", "超预期", "积极"];
    private static readonly string[] NegativeWords =
        ["利空", "下跌", "回落", "风险", "立案", "处罚", "减持", "解禁", "亏损", "下滑", "萎缩", "净流出", "收紧", "警告", "退市", "跌停", "暴跌", "承压", "不及预期", "谨慎"];
    private static readonly (string Theme, string[] Words)[] PolicyThemes =
    [
        ("货币政策", ["货币政策", "降准", "降息", "LPR", "MLF", "逆回购", "流动性", "利率"]),
        ("财政与内需", ["财政", "特别国债", "专项债", "扩大内需", "促消费", "以旧换新", "设备更新", "补贴", "税收"]),
        ("资本市场", ["证监会", "资本市场", "中长期资金", "并购重组", "北交所", "上市制度", "注册制"]),
        ("产业与科技", ["产业政策", "新质生产力", "十五五", "科技创新", "反内卷", "算力", "人工智能", "芯片", "制造"]),
        ("房地产与民企", ["房地产", "楼市", "民营经济", "融资", "住房"])
    ];

    private RuleAnalysis BuildRuleAnalysis(string sectorName, List<NewsRow> all)
    {
        var positive = 0;
        var negative = 0;
        foreach (var row in all)
        {
            var text = $"{row.Title} {row.Summary}";
            positive += PositiveWords.Count(word => text.Contains(word, StringComparison.Ordinal));
            negative += NegativeWords.Count(word => text.Contains(word, StringComparison.Ordinal));
        }

        var sentiment = positive > negative + 1 ? "偏多" : negative > positive + 1 ? "偏空" : "中性";
        var sentimentSummary = all.Count == 0
            ? "未获取到新闻，无法判断舆论情绪。"
            : $"过去一周共 {all.Count} 条相关资讯，正面关键词 {positive} 次、负面关键词 {negative} 次，舆论情绪整体{sentiment}。" +
              (positive == negative ? "多空信息基本均衡。" : positive > negative ? "偏正面信息占优。" : "偏负面信息占优。");

        var policyRows = all.Where(r => r.Category == "policy").Take(6).ToList();
        var themeParts = new List<string>();
        foreach (var (theme, words) in PolicyThemes)
        {
            var count = policyRows.Count(r => words.Any(w => $"{r.Title} {r.Summary}".Contains(w, StringComparison.Ordinal)));
            if (count > 0)
                themeParts.Add($"{theme}（{count} 条）");
        }

        var policyText = policyRows.Count == 0
            ? "过去一周未抓取到明确的宏观政策新闻；可结合资金流方向观察政策预期。"
            : $"过去一周政策相关信息 {policyRows.Count} 条，重点方向：{string.Join("、", themeParts)}。" +
              "主要标题：" + string.Join("；", policyRows.Take(3).Select(r => $"《{r.Title}》（{r.Source}）")) + "。";
        if (!string.IsNullOrWhiteSpace(sectorName) && !string.IsNullOrWhiteSpace(AnalysisScopeText))
            policyText += $" 针对{sectorName}板块，请重点核对上述政策中与行业供需、监管与补贴相关的表述。";

        var inflowSectors = _snapshot?.Sectors.Where(s => s.Net > 0).OrderByDescending(s => s.Net).Take(3).ToList() ?? [];
        var outflowSectors = _snapshot?.Sectors.Where(s => s.Net < 0).OrderBy(s => s.Net).Take(3).ToList() ?? [];
        var focusText = inflowSectors.Count == 0 && outflowSectors.Count == 0
            ? "暂无资金流数据。"
            : $"资金净流入居前：{string.Join("、", inflowSectors.Select(s => $"{s.Name}（{SignedYi(s.Net)}）"))}；" +
              $"净流出居前：{string.Join("、", outflowSectors.Select(s => $"{s.Name}（{SignedYi(s.Net)}）"))}。";
        var sectorNews = all.Where(r => r.Category == "sector").Take(3).ToList();
        if (sectorNews.Count > 0)
            focusText += " 相关板块资讯：" + string.Join("；", sectorNews.Select(r => $"《{r.Title}》"));

        var flowText = _snapshot is null
            ? "暂无资金流数据。"
            : $"全市场流入 {_snapshot.Inflow:N2} 亿、流出 {_snapshot.Outflow:N2} 亿，净额 {SignedYi(_snapshot.Net)}，主力净额 {SignedYi(_snapshot.MainNet)}。" +
              (_snapshot.Net >= 0 ? "资金面整体偏流入。" : "资金面整体偏流出，注意控制仓位与追高风险。");
        if (!string.IsNullOrWhiteSpace(sectorName) && _snapshot is not null)
        {
            var sector = _snapshot.Sectors.FirstOrDefault(s => s.Name == sectorName);
            if (sector is not null)
            {
                var members = _stocks.Where(s => s.Sector == sector.Name).ToList();
                var topIn = members.Where(s => s.Net > 0).OrderByDescending(s => s.Net).Take(3).Select(s => s.Name);
                var topOut = members.Where(s => s.Net < 0).OrderBy(s => s.Net).Take(3).Select(s => s.Name);
                flowText += $" {sector.Name}板块净{SignedYi(sector.Net)}（主力 {SignedYi(sector.MainNet)}）；" +
                            $"净流入居前个股：{string.Join("、", topIn)}；净流出居前：{string.Join("、", topOut)}。";
            }
        }

        var citations = new List<NewsRow>();
        foreach (var row in policyRows.Take(5))
            citations.Add(new NewsRow(row.Item, "宏观政策"));
        foreach (var row in all.Where(r => r.Category == "sector").Take(4))
            if (citations.All(c => c.Url != row.Url))
                citations.Add(new NewsRow(row.Item, "板块资讯"));
        foreach (var row in all.Where(r => r.Category == "market").Take(3))
            if (citations.All(c => c.Url != row.Url))
                citations.Add(new NewsRow(row.Item, "市场热点"));

        return new RuleAnalysis
        {
            Sentiment = sentiment,
            SentimentSummary = sentimentSummary,
            MacroPolicy = policyText,
            MarketFocus = focusText,
            FlowView = flowText,
            Risks = "以上为基于公开资讯标题 / 摘要与实时资金流的规则化摘要，不构成投资建议；资金流数据为盘中统计，可能与收盘数据存在差异，请以原文与交易所公告为准。",
            Citations = citations
        };
    }

    private const string AnalysisSystemPrompt = """
        你是 A 股资金面与宏观政策研究员。根据给定的资金流快照与过去一周（含今天）的新闻列表做分析，只输出 JSON，不要 Markdown。
        JSON 结构：
        {
          "sentiment": "偏多 | 偏空 | 中性",
          "sentimentSummary": "过去一周舆论情绪总结，2–4 句，说明主要依据",
          "macroPolicy": "宏观政策分析，3–6 句：政策方向、重点举措、对市场与资金面的影响",
          "marketFocus": "市场主线与热点板块，2–4 句，结合资金流入流出",
          "flowView": "资金面解读，2–4 句：净流入 / 流出方向、主力动向、值得跟踪的板块或个股",
          "risks": "风险与反证，1–3 句",
          "citations": [{"news": 新闻编号整数, "reason": "该新闻支持哪个观点（简短）"}]
        }
        规则：
        - citations 只能引用【新闻列表】里给出的编号，至少 3 条（新闻足够时），优先覆盖宏观政策与资金主线；
        - 不要编造新闻里没有的事实；无法确定的内容要写明不确定；
        - 结论只基于给定的资金流与新闻，不构成投资建议；
        - 全部使用简体中文，语言简洁、具体，避免空话。
        """;

    // ------------------------------------------------------------------ 打开原文链接

    [RelayCommand]
    private void OpenLink(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url.Trim(), UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ToastService.Error("打开原文链接失败", ex.Message);
        }
    }

    private static string SignedYi(double value)
        => value >= 0 ? $"+{value:N2} 亿" : $"{value:N2} 亿";

    private static string SignedPct(double value)
        => value >= 0 ? $"+{value:0.00}%" : $"{value:0.00}%";
}
