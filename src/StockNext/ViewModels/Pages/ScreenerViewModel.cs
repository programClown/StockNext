using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StockNext.Data.Models;
using StockNext.Data.Services;
using StockNext.Services;
using TKCode.Arc;

namespace StockNext.ViewModels.Pages;

public partial class ScreenerViewModel : ObservableObject
{
    private readonly IStockDataService _data;
    private readonly ReportService _reports;
    private ScreenResult? _lastResult;

    public ScreenerViewModel(IStockDataService data, ReportService reports)
    {
        _data = data;
        _reports = reports;
        Sectors = ["全部行业", .. SectorCatalog.Names()];
    }

    public List<string> Sectors { get; }
    public ObservableCollection<StockRow> Rows { get; } = [];
    public ObservableCollection<DataGridRow> GridRows { get; } = [];

    [ObservableProperty] private string _selectedUniverse = "all";
    [ObservableProperty] private string _selectedSector = "全部行业";
    [ObservableProperty] private string _minChange = string.Empty;
    [ObservableProperty] private string _maxChange = string.Empty;
    [ObservableProperty] private string _minPe = string.Empty;
    [ObservableProperty] private string _maxPe = string.Empty;
    [ObservableProperty] private string _minCap = string.Empty;
    [ObservableProperty] private string _maxCap = string.Empty;
    [ObservableProperty] private string _minTurnover = string.Empty;
    [ObservableProperty] private string _minVolumeRatio = string.Empty;
    [ObservableProperty] private string _rsiMin = string.Empty;
    [ObservableProperty] private string _rsiMax = string.Empty;
    [ObservableProperty] private string _maMode = "any";
    [ObservableProperty] private string _keyword = string.Empty;
    [ObservableProperty] private string _minDrawdown = string.Empty;
    [ObservableProperty] private string _maxPosition = string.Empty;
    [ObservableProperty] private string _streakMode = "any";
    [ObservableProperty] private string _minStreakDays = string.Empty;
    [ObservableProperty] private string _flatDays = string.Empty;
    [ObservableProperty] private string _nearYears = string.Empty;
    [ObservableProperty] private string _nearYearPosition = string.Empty;
    [ObservableProperty] private string _limit = "50";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusText = "设置条件后点击「开始选股」。";
    [ObservableProperty] private string _resultCaption = "尚未运行";
    [ObservableProperty] private string _sourceText = "实时行情";
    [ObservableProperty] private string _conditionsText = "全市场扫描";
    [ObservableProperty] private bool _hasResult;
    [ObservableProperty] private bool _isFiltersExpanded = true;

    public bool ShowFilters => IsFiltersExpanded;
    public string FilterToggleText => IsFiltersExpanded ? "收起条件" : "展开条件";

    partial void OnIsFiltersExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowFilters));
        OnPropertyChanged(nameof(FilterToggleText));
    }

    [RelayCommand]
    private void ToggleFilters()
    {
        IsFiltersExpanded = !IsFiltersExpanded;
        ToastService.Info(IsFiltersExpanded ? "已展开筛选条件" : "已收起筛选条件", id: "screener:filters");
    }

    public Task ActivateAsync(CancellationToken ct = default)
    {
        // 首次进入不自动扫全市场：页面立刻可用，用户点「开始选股」再计算。
        if (!HasResult)
            StatusText = "设置条件后点击「开始选股」。";
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task RunAsync() => RunCoreAsync(CancellationToken.None);

    private async Task RunCoreAsync(CancellationToken ct)
    {
        if (IsBusy)
            return;

        try
        {
            IsBusy = true;
            StatusText = "正在扫描…";
            var request = BuildRequest();
            var result = await _data.ScreenAsync(request, "手动筛选", ct).ConfigureAwait(true);
            Apply(result);
            StatusText = result.Source == "unavailable" ? result.Note : "选股完成";
            if (result.Source == "unavailable")
                ToastService.Warning("选股未执行", result.Note);
            else
                ToastService.Success("选股完成", $"命中 {result.Matched} 只 / 扫描 {result.Scanned} 只 · {SourceText}");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            StatusText = $"选股失败：{ex.Message}";
            ToastService.Error("选股失败", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Reset()
    {
        SelectedUniverse = "all";
        SelectedSector = "全部行业";
        MinChange = MaxChange = MinPe = MaxPe = MinCap = MaxCap = string.Empty;
        MinTurnover = MinVolumeRatio = RsiMin = RsiMax = Keyword = string.Empty;
        MinDrawdown = MaxPosition = MinStreakDays = FlatDays = string.Empty;
        NearYears = NearYearPosition = string.Empty;
        StreakMode = "any";
        MaMode = "any";
        Limit = "50";
        StatusText = "已重置条件。";
        ToastService.Info("已重置筛选条件");
    }

    [RelayCommand]
    private async Task GenerateReportAsync()
    {
        if (_lastResult is null || _lastResult.Source == "unavailable")
        {
            StatusText = "当前没有有效的实时选股结果，无法生成报告。";
            return;
        }

        try
        {
            IsBusy = true;
            var report = await _reports.SaveScreenAsync(_lastResult, "手动筛选").ConfigureAwait(true);
            StatusText = $"报告已生成：{report.Title}";
            ToastService.Success("报告已生成", report.Title);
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

    private ScreenRequest BuildRequest()
    {
        var steps = new List<StrategyStep>();
        if (SelectedSector != "全部行业")
            steps.Add(Step("sector", "行业过滤", $"只看 {SelectedSector}", ("sector", SelectedSector)));
        AddRange(steps, "change", "涨跌幅", "min", MinChange, "max", MaxChange);
        AddRange(steps, "pe", "市盈率", "min", MinPe, "max", MaxPe);
        AddRange(steps, "cap", "总市值", "min", MinCap, "max", MaxCap);
        AddRange(steps, "rsi", "RSI", "min", RsiMin, "max", RsiMax);
        AddRange(steps, "turnover", "换手率", "min", MinTurnover);
        AddRange(steps, "volume", "量比", "min", MinVolumeRatio);
        if (MaMode is "above" or "below")
            steps.Add(Step("ma", "均线", MaMode == "above" ? "站上 20 日线" : "跌破 20 日线", ("mode", MaMode)));
        if (TryPositive(MinDrawdown, out var drawdown))
            steps.Add(Step("drawdown", "回撤幅度", $"距历史高点回撤 ≥ {drawdown:0.##}%", ("min", drawdown.ToString("0.##", CultureInfo.InvariantCulture))));
        if (TryPositive(MaxPosition, out var position))
            steps.Add(Step("lowpos", "历史位置", $"历史区间分位 ≤ {position:0.##}%", ("max", position.ToString("0.##", CultureInfo.InvariantCulture))));
        if (StreakMode is "up" or "down")
        {
            var days = TryPositive(MinStreakDays, out var parsedDays) ? (int)Math.Round(parsedDays) : 3;
            steps.Add(Step("streak", "连续涨跌",
                $"当前{(StreakMode == "down" ? "连跌" : "连涨")} ≥ {days} 天",
                ("mode", StreakMode),
                ("min", days.ToString(CultureInfo.InvariantCulture))));
        }

        if (TryPositive(FlatDays, out var flatDays))
        {
            var days = (int)Math.Round(flatDays);
            steps.Add(Step("flat", "横盘整理", $"近 {days} 日横盘（振幅 ≤ 5%）",
                ("days", days.ToString(CultureInfo.InvariantCulture)), ("amp", "5")));
        }

        if (TryPositive(NearYears, out var nearYears))
        {
            var pct = TryPositive(NearYearPosition, out var nearPct) ? nearPct : 20;
            steps.Add(Step("yearlow", "近 n 年低位",
                $"近 {nearYears:0.#} 年低位（区间分位 ≤ {pct:0.#}%）",
                ("years", nearYears.ToString("0.##", CultureInfo.InvariantCulture)),
                ("pct", pct.ToString("0.##", CultureInfo.InvariantCulture))));
        }

        if (!string.IsNullOrWhiteSpace(Keyword))
            steps.Add(Step("keyword", "关键词", Keyword.Trim(), ("keyword", Keyword.Trim())));

        var limit = int.TryParse(Limit, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 50;
        return new ScreenRequest
        {
            Universe = SelectedUniverse,
            Limit = Math.Clamp(limit, 1, 500),
            Steps = steps
        };
    }

    private static StrategyStep Step(string kind, string title, string description,
        params (string Key, string Value)[] parameters)
        => new()
        {
            Kind = kind,
            Title = title,
            Description = description,
            Params = parameters.ToDictionary(p => p.Key, p => p.Value)
        };

    private static void AddRange(List<StrategyStep> steps, string kind, string title, string minKey, string min,
        string? maxKey = null, string? max = null)
    {
        if (string.IsNullOrWhiteSpace(min) && string.IsNullOrWhiteSpace(max))
            return;

        var parameters = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(min))
            parameters[minKey] = min.Trim();
        if (maxKey is not null && !string.IsNullOrWhiteSpace(max))
            parameters[maxKey] = max.Trim();
        steps.Add(new StrategyStep
        {
            Kind = kind,
            Title = title,
            Description = Describe(parameters),
            Params = parameters
        });
    }

    private static bool TryPositive(string? text, out double value)
        => double.TryParse((text ?? string.Empty).Replace("%", string.Empty).Trim(), NumberStyles.Float,
            CultureInfo.InvariantCulture, out value) && value > 0;

    private static string Describe(Dictionary<string, string> parameters)
    {
        var min = parameters.GetValueOrDefault("min", "");
        var max = parameters.GetValueOrDefault("max", "");
        return $"{(min.Length > 0 ? $"≥ {min}" : "")}{(min.Length > 0 && max.Length > 0 ? "，" : "")}{(max.Length > 0 ? $"≤ {max}" : "")}";
    }

    private void Apply(ScreenResult result)
    {
        _lastResult = result;
        Rows.Clear();
        GridRows.Clear();
        foreach (var quote in result.Rows)
        {
            Rows.Add(new StockRow(quote));
            GridRows.Add(new DataGridRow(quote.Code)
            {
                { "code", quote.Code },
                { "name", quote.Name },
                { "sector", string.IsNullOrWhiteSpace(quote.Sector) ? "—" : quote.Sector },
                { "price", (decimal)quote.Price },
                { "change", (decimal)quote.ChangePercent },
                { "turnover", (decimal)quote.TurnoverRate },
                { "pe", (decimal)quote.Pe },
                { "rsi", (decimal)quote.Rsi14 },
                { "signals", string.Join(" · ", quote.Signals) }
            });
        }

        ResultCaption = result.Source == "unavailable" ? "未执行" : $"命中 {result.Matched} 只 / 扫描 {result.Scanned} 只";
        SourceText = result.Source switch
        {
            "unavailable" => "实时数据不可用",
            "tushare" => "Tushare 实时行情",
            "sina" => "新浪实时行情",
            _ => "Python 实时行情"
        };
        ConditionsText = result.Conditions.Count > 0 ? string.Join("；", result.Conditions) : "—";
        HasResult = result.Source != "unavailable";
        if (!string.IsNullOrWhiteSpace(result.Note) && result.Source == "unavailable")
            StatusText = result.Note;
    }
}
