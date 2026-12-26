using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StockNext.Data.Models;
using StockNext.Data.Services;
using StockNext.Services;
using TKCode.Arc;

namespace StockNext.ViewModels.Pages;

/// <summary>
/// 个股档案：输入股票代码 → 拉取 F10 简况与历史日线（失败时直接提示错误，不用演示数据）→
/// 统计历史高低点、近 n 年低位、连续上涨 / 下跌天数、横盘区间、低位横盘与成交密集区。
/// 每次分析都重新取数，不保存、不展示历史分析结果。
/// </summary>
public partial class ProfileViewModel : ObservableObject
{
    private readonly IStockDataService _data;
    private readonly ReportService _reports;
    private readonly ICninfoClient _cninfo;
    private ProfileAnalysis? _analysis;

    public ProfileViewModel(IStockDataService data, ReportService reports, ICninfoClient cninfo)
    {
        _data = data;
        _reports = reports;
        _cninfo = cninfo;
    }

    public ObservableCollection<DataGridRow> FactRows { get; } = [];
    public ObservableCollection<DataGridRow> StatRows { get; } = [];
    public ObservableCollection<DataGridRow> LevelRows { get; } = [];
    public ObservableCollection<DataGridRow> StreakRows { get; } = [];
    public ObservableCollection<DataGridRow> FlatRows { get; } = [];
    public ObservableCollection<DataGridRow> LowBaseRows { get; } = [];
    public ObservableCollection<DataGridRow> YearLowRows { get; } = [];

    [ObservableProperty] private string _code = "600519";
    [ObservableProperty] private string _streakDaysText = "3";
    [ObservableProperty] private string _flatDaysText = "10";
    [ObservableProperty] private string _flatAmpText = "5";
    [ObservableProperty] private string _lowBaseMonthsText = "6";
    [ObservableProperty] private string _lowBaseAmpText = "20";
    [ObservableProperty] private string _nearYearsText = "3";
    [ObservableProperty] private string _statusText = "输入 A 股代码，生成 F10 与走势形态档案。";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _hasAnalysis;
    [ObservableProperty] private string _activeTab = "f10";
    [ObservableProperty] private string _headerTitle = string.Empty;
    [ObservableProperty] private string _headerSubtitle = string.Empty;
    [ObservableProperty] private string _verdictText = string.Empty;
    [ObservableProperty] private string _summaryText = string.Empty;
    [ObservableProperty] private string _sourceText = string.Empty;
    [ObservableProperty] private string _streakHint = string.Empty;
    [ObservableProperty] private string _flatHint = string.Empty;
    [ObservableProperty] private string _lowBaseHint = string.Empty;
    [ObservableProperty] private BadgeTone _verdictTone = BadgeTone.Info;

    // KPI
    [ObservableProperty] private double _closeValue;
    [ObservableProperty] private string _closeContext = "最新收盘";
    [ObservableProperty] private double _lowValue;
    [ObservableProperty] private string _lowContext = "历史最低收盘";
    [ObservableProperty] private double _highValue;
    [ObservableProperty] private string _highContext = "历史最高收盘";
    [ObservableProperty] private double _percentileValue;
    [ObservableProperty] private string _percentileContext = "历史收盘分位";
    [ObservableProperty] private string _closeValueText = "—";
    [ObservableProperty] private string _lowValueText = "—";
    [ObservableProperty] private string _highValueText = "—";
    [ObservableProperty] private string _percentileText = "—";
    [ObservableProperty] private IReadOnlyList<ChartPoint> _pricePoints = [];

    // 区间曲线（连涨连跌 / 横盘 / 低位横盘）与弹出的小窗
    [ObservableProperty] private IReadOnlyList<ChartPoint> _intervalChartPoints = [];
    [ObservableProperty] private string _intervalChartTitle = string.Empty;
    [ObservableProperty] private string _intervalChartSubtitle = string.Empty;
    [ObservableProperty] private bool _hasIntervalChart;
    [ObservableProperty] private bool _isChartPopupOpen;

    public bool IsF10Tab => ActiveTab == "f10";
    public bool IsExtremeTab => ActiveTab == "extremes";
    public bool IsStreakTab => ActiveTab == "streaks";
    public bool IsFlatTab => ActiveTab == "flat";
    public bool HasStreaks => StreakRows.Count > 0;
    public bool HasFlats => FlatRows.Count > 0;
    public bool HasLowBases => LowBaseRows.Count > 0;
    public bool HasLevels => LevelRows.Count > 0;

    partial void OnActiveTabChanged(string value)
    {
        OnPropertyChanged(nameof(IsF10Tab));
        OnPropertyChanged(nameof(IsExtremeTab));
        OnPropertyChanged(nameof(IsStreakTab));
        OnPropertyChanged(nameof(IsFlatTab));
        if (value is "streaks" or "flat")
            ShowDefaultChartForTab(value);
    }

    public Task ActivateAsync(CancellationToken ct = default) => Task.CompletedTask;

    [RelayCommand]
    private async Task AnalyzeAsync()
    {
        if (IsBusy)
            return;

        var code = NormalizeCode(Code);
        if (code.Length != 6)
        {
            StatusText = "请输入 6 位 A 股代码，例如 600519。";
            ToastService.Warning("请输入 6 位股票代码", "例如 600519");
            return;
        }

        var options = new ProfileOptions
        {
            StreakMinDays = ParseInt(StreakDaysText, 3),
            FlatMinDays = ParseInt(FlatDaysText, 10),
            FlatAmplitudePct = ParseDouble(FlatAmpText, 5),
            LowBaseMinMonths = ParseInt(LowBaseMonthsText, 6),
            LowBaseAmplitudePct = ParseDouble(LowBaseAmpText, 20),
            NearYears = ParseInt(NearYearsText, 3)
        };
        try
        {
            IsBusy = true;
            StatusText = $"正在获取 {code} 的 F10 简况与前复权日线，并统计高低点 / 连涨连跌 / 横盘 / 低位横盘…";

            var seriesTask = _data.GetTurtleSeriesAsync(code);
            var profileTask = _data.GetProfileAsync(code);
            await Task.WhenAll(seriesTask, profileTask).ConfigureAwait(true);
            var series = seriesTask.Result;
            var profile = profileTask.Result;

            if (series.Source == "unavailable" || series.Bars.Count == 0)
            {
                HasAnalysis = false;
                StatusText = string.IsNullOrWhiteSpace(series.Note)
                    ? "前复权日线获取失败，无法生成个股档案。"
                    : series.Note;
                ToastService.Warning("个股档案未生成", StatusText);
                return;
            }

            if (string.IsNullOrWhiteSpace(series.Name) || series.Name == code)
            {
                try
                {
                    var info = await _cninfo.ResolveStockAsync(code).ConfigureAwait(true);
                    if (!string.IsNullOrWhiteSpace(info.Name))
                        series.Name = info.Name;
                    if (string.IsNullOrWhiteSpace(profile.Name) || profile.Name == code)
                        profile.Name = info.Name;
                }
                catch (Exception ex)
                {
                    AppLog.Write("profile name lookup skipped " + ex.Message);
                }
            }

            var analysis = await Task.Run(() => StockProfileAnalyzer.Analyze(series, profile, options)).ConfigureAwait(true);

            try
            {
                await _reports.SaveProfileAsync(analysis).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                AppLog.Write("profile report save failed " + ex);
            }

            Apply(analysis);
            StatusText = $"分析完成（已生成报告）：{analysis.Summary}";
            ToastService.Success("个股档案已生成", $"{analysis.Name}（{analysis.Code}）· 已生成报告");
        }
        catch (Exception ex)
        {
            HasAnalysis = false;
            StatusText = $"分析失败：{ex.Message}";
            AppLog.Write("profile analyze failed " + ex);
            ToastService.Error("个股档案分析失败", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Apply(ProfileAnalysis a)
    {
        _analysis = a;
        HasAnalysis = true;
        if (ActiveTab != "f10")
            ActiveTab = "f10";
        IsChartPopupOpen = false;
        ClearIntervalChart();

        CloseValueText = a.LastClose.ToString("N2", CultureInfo.InvariantCulture);
        LowValueText = a.LowestClose.Price.ToString("N2", CultureInfo.InvariantCulture);
        HighValueText = a.HighestClose.Price.ToString("N2", CultureInfo.InvariantCulture);
        PercentileText = $"{a.HistoricPercentile:0.0}%";

        StreakDaysText = a.Options.StreakMinDays.ToString(CultureInfo.InvariantCulture);
        FlatDaysText = a.Options.FlatMinDays.ToString(CultureInfo.InvariantCulture);
        FlatAmpText = a.Options.FlatAmplitudePct.ToString("0.##", CultureInfo.InvariantCulture);
        LowBaseMonthsText = a.Options.LowBaseMinMonths.ToString(CultureInfo.InvariantCulture);
        LowBaseAmpText = a.Options.LowBaseAmplitudePct.ToString("0.##", CultureInfo.InvariantCulture);
        NearYearsText = a.Options.NearYears.ToString(CultureInfo.InvariantCulture);

        HeaderTitle = $"{a.Name}（{a.Code}）";
        var sourceLabel = a.Source.Contains("tushare", StringComparison.OrdinalIgnoreCase)
            ? $"Tushare Pro 前复权日线（{a.Adjust}）"
            : $"实时行情（{a.Source}，{a.Adjust}）";
        var profileSource = string.IsNullOrWhiteSpace(a.Profile.Source)
            ? string.Empty
            : $" · F10：{ProfileSourceLabel(a.Profile.Source)}";
        HeaderSubtitle = $"{sourceLabel} · {a.FirstDate} ～ {a.LastDate} · {a.BarCount} 根日 K{profileSource}";
        VerdictText = a.Verdict;
        VerdictTone = a.VerdictTone switch
        {
            "good" => BadgeTone.Success,
            "warn" => BadgeTone.Warning,
            _ => BadgeTone.Info
        };
        SummaryText = a.Summary;
        SourceText = a.Profile.Source == "unavailable" ? "F10 未获取" : "实时数据";

        CloseValue = a.LastClose;
        CloseContext = $"{a.LastDate} · {a.LastChangePct:+0.00;-0.00;0.00}%";
        LowValue = a.LowestClose.Price;
        LowContext = $"历史最低收盘 · {a.LowestClose.Date}";
        HighValue = a.HighestClose.Price;
        HighContext = $"历史最高收盘 · {a.HighestClose.Date} · 距最高 {a.HighestClose.FromNowPct:+0.0;-0.0;0.0}%";
        PercentileValue = a.HistoricPercentile;
        PercentileContext = $"全部历史收盘分位 · 区间位置 {a.RangePosition:0.0}%";

        FactRows.Clear();
        foreach (var fact in a.Facts)
            FactRows.Add(new DataGridRow(fact.Label) { { "label", fact.Label }, { "value", fact.Value } });

        StatRows.Clear();
        foreach (var stat in a.Stats)
            StatRows.Add(new DataGridRow(stat.Label) { { "label", stat.Label }, { "value", stat.Value }, { "note", stat.Note } });

        LevelRows.Clear();
        foreach (var level in a.Levels)
        {
            LevelRows.Add(new DataGridRow(level.PriceRange)
            {
                { "range", level.PriceRange },
                { "center", (decimal)level.Center },
                { "share", (decimal)level.VolumeSharePct },
                { "distance", (decimal)level.DistancePct },
                { "role", level.Role }
            });
        }

        YearLowRows.Clear();
        foreach (var y in a.YearLows)
        {
            YearLowRows.Add(new DataGridRow(y.Label)
            {
                { "label", $"{y.Label}（{y.Bars} 根）" },
                { "startDate", y.StartDate },
                { "lowClose", (decimal)y.LowClose },
                { "lowDate", y.LowCloseDate },
                { "lowPrice", (decimal)y.LowPrice },
                { "highClose", (decimal)y.HighClose },
                { "percentile", (decimal)y.CurrentPercentile },
                { "fromLow", (decimal)y.FromLowPct },
                { "fromHigh", (decimal)y.FromHighPct },
                { "zone", y.InLowZone ? "低位（≤20%）" : "—" }
            });
        }

        StreakRows.Clear();
        foreach (var streak in a.Streaks)
        {
            StreakRows.Add(new DataGridRow($"{streak.Kind}-{streak.StartDate}")
            {
                { "kind", streak.Kind == "up" ? "连涨" : "连跌" },
                { "days", streak.Days },
                { "startDate", streak.StartDate },
                { "endDate", streak.EndDate },
                { "startPrice", (decimal)streak.StartPrice },
                { "endPrice", (decimal)streak.EndPrice },
                { "change", (decimal)streak.ChangePct },
                { "current", streak.IsCurrent ? "延续至今" : "—" }
            });
        }

        FlatRows.Clear();
        foreach (var flat in a.FlatRanges)
        {
            FlatRows.Add(new DataGridRow(flat.StartDate)
            {
                { "startDate", flat.StartDate },
                { "endDate", flat.EndDate },
                { "days", flat.Days },
                { "low", (decimal)flat.Low },
                { "high", (decimal)flat.High },
                { "center", (decimal)flat.Center },
                { "amp", (decimal)flat.AmplitudePct },
                { "volume", flat.AvgVolume.ToString("N0", CultureInfo.InvariantCulture) },
                { "current", flat.IsCurrent ? "延续至今" : "—" }
            });
        }

        LowBaseRows.Clear();
        foreach (var b in a.LowBases)
        {
            LowBaseRows.Add(new DataGridRow(b.StartDate)
            {
                { "startDate", b.StartDate },
                { "endDate", b.EndDate },
                { "months", (decimal)b.Months },
                { "days", b.Days },
                { "low", (decimal)b.Low },
                { "high", (decimal)b.High },
                { "avg", (decimal)b.AvgPrice },
                { "amp", (decimal)b.AmplitudePct },
                { "percentile", (decimal)b.Percentile },
                { "current", b.IsCurrent ? "延续至今" : "—" }
            });
        }

        var o = a.Options;
        StreakHint = a.Streaks.Count == 0
            ? $"没有连续 ≥ {o.StreakMinDays} 天的上涨或下跌区间（按收盘价逐日比较）。可把 n 调小后重新分析。"
            : $"共 {a.Streaks.Count} 段满足「连续 ≥ {o.StreakMinDays} 天」，按天数从长到短列出；当前{(a.CurrentStreakKind == "up" ? "连涨" : a.CurrentStreakKind == "down" ? "连跌" : "无连续")} {a.CurrentStreakDays} 天。";
        FlatHint = a.FlatRanges.Count == 0
            ? $"没有找到「收盘价振幅 ≤ {o.FlatAmplitudePct:0.##}% 且持续 ≥ {o.FlatMinDays} 天」的横盘区间，可放宽阈值后重新分析。"
            : $"共 {a.FlatRanges.Count} 段横盘（振幅 ≤ {o.FlatAmplitudePct:0.##}%、≥ {o.FlatMinDays} 天，互不重叠）；当前已连续横盘 {a.CurrentFlatDays} 天。";
        LowBaseHint = a.LowBases.Count == 0
            ? $"没有找到「持续 ≥ {o.LowBaseMinMonths} 个月、振幅 ≤ {o.LowBaseAmplitudePct:0.##}%、区间均价处于历史 {o.LowBaseMaxPercentile:0}% 分位以下」的低位横盘区间，可放宽月数 / 振幅后重新分析。"
            : $"共 {a.LowBases.Count} 段低位横盘（≥ {o.LowBaseMinMonths} 个月、振幅 ≤ {o.LowBaseAmplitudePct:0.##}%、均价分位 ≤ {o.LowBaseMaxPercentile:0}%），按持续时长从长到短。";

        // 价格曲线：最近 120 个交易日收盘价（随分析结果一起保存，历史回看也能显示）。
        PricePoints = BuildPricePoints(a.RecentBars);

        OnPropertyChanged(nameof(HasStreaks));
        OnPropertyChanged(nameof(HasFlats));
        OnPropertyChanged(nameof(HasLowBases));
        OnPropertyChanged(nameof(HasLevels));
        StatusText = a.Summary;
    }

    // ---------------- 区间曲线（连涨连跌 / 横盘 / 低位横盘）与弹出小窗 ----------------

    [RelayCommand]
    private void OpenChartPopup()
    {
        if (HasIntervalChart)
            IsChartPopupOpen = true;
    }

    [RelayCommand]
    private void CloseChartPopup() => IsChartPopupOpen = false;

    /// <summary>点击「连涨连跌」表格的某一行：展示该区间的收盘曲线。</summary>
    public void SelectStreakChart(string? key)
    {
        if (_analysis is null || string.IsNullOrWhiteSpace(key))
            return;
        var streak = _analysis.Streaks.FirstOrDefault(s => $"{s.Kind}-{s.StartDate}" == key);
        if (streak is null)
            return;
        var label = streak.Kind == "up" ? "连涨" : "连跌";
        SetIntervalChart(
            $"{label} {streak.Days} 天 · {streak.StartDate} ～ {streak.EndDate}",
            $"基准价 {streak.StartPrice:N2} → 终点 {streak.EndPrice:N2}，区间涨跌 {streak.ChangePct:+0.0;-0.0;0.0}%{(streak.IsCurrent ? "（延续至今）" : string.Empty)}",
            streak.StartDate, streak.EndDate);
    }

    /// <summary>点击「横盘区间」表格的某一行：展示该横盘区间的收盘曲线。</summary>
    public void SelectFlatChart(string? startDate)
    {
        if (_analysis is null || string.IsNullOrWhiteSpace(startDate))
            return;
        var flat = _analysis.FlatRanges.FirstOrDefault(f => f.StartDate == startDate);
        if (flat is null)
            return;
        SetIntervalChart(
            $"横盘 {flat.Days} 天 · {flat.StartDate} ～ {flat.EndDate}",
            $"区间 {flat.Low:N2}–{flat.High:N2}，中枢 {flat.Center:N2}，振幅 {flat.AmplitudePct:0.0}%{(flat.IsCurrent ? "（延续至今）" : string.Empty)}",
            flat.StartDate, flat.EndDate);
    }

    /// <summary>点击「低位横盘区间」表格的某一行：展示该低位横盘区间的收盘曲线。</summary>
    public void SelectLowBaseChart(string? startDate)
    {
        if (_analysis is null || string.IsNullOrWhiteSpace(startDate))
            return;
        var range = _analysis.LowBases.FirstOrDefault(b => b.StartDate == startDate);
        if (range is null)
            return;
        SetIntervalChart(
            $"低位横盘 {range.Months:0.0} 个月 · {range.StartDate} ～ {range.EndDate}",
            $"区间 {range.Low:N2}–{range.High:N2}，均价 {range.AvgPrice:N2}，振幅 {range.AmplitudePct:0.0}%，均价分位 {range.Percentile:0.0}%{(range.IsCurrent ? "（延续至今）" : string.Empty)}",
            range.StartDate, range.EndDate);
    }

    private void ShowDefaultChartForTab(string tab)
    {
        if (_analysis is null)
            return;
        if (tab == "streaks")
        {
            var first = _analysis.Streaks.FirstOrDefault();
            if (first is not null)
                SelectStreakChart($"{first.Kind}-{first.StartDate}");
            else
                ClearIntervalChart("当前没有满足阈值的连续涨跌区间，可调小 n 后重新生成。");
        }
        else if (tab == "flat")
        {
            var lowBase = _analysis.LowBases.FirstOrDefault();
            if (lowBase is not null)
                SelectLowBaseChart(lowBase.StartDate);
            else if (_analysis.FlatRanges.FirstOrDefault() is { } flat)
                SelectFlatChart(flat.StartDate);
            else
                ClearIntervalChart("当前没有满足阈值的横盘或低位横盘区间，可放宽阈值后重新生成。");
        }
    }

    private void SetIntervalChart(string title, string subtitle, string startDate, string endDate)
    {
        IntervalChartTitle = title;
        var bars = _analysis?.HistoryBars ?? [];
        if (bars.Count == 0)
        {
            IntervalChartSubtitle = "这条历史记录没有保存日线明细，重新分析一次即可查看曲线。";
            IntervalChartPoints = [];
            HasIntervalChart = false;
            return;
        }

        var startIndex = -1;
        var endIndex = -1;
        for (var i = 0; i < bars.Count; i++)
        {
            if (startIndex < 0 && string.Equals(bars[i].Date, startDate, StringComparison.Ordinal))
                startIndex = i;
            if (string.Equals(bars[i].Date, endDate, StringComparison.Ordinal))
                endIndex = i;
        }

        if (startIndex < 0 || endIndex < 0 || endIndex < startIndex)
        {
            IntervalChartSubtitle = $"{subtitle}（日线中未找到该区间）";
            IntervalChartPoints = [];
            HasIntervalChart = false;
            return;
        }

        const int padding = 5;
        var from = Math.Max(0, startIndex - padding);
        var to = Math.Min(bars.Count - 1, endIndex + padding);
        var points = new List<ChartPoint>(to - from + 1);
        for (var i = from; i <= to; i++)
        {
            var bar = bars[i];
            if (!DateTime.TryParse(bar.Date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                date = DateTime.Today;
            points.Add(new ChartPoint(date, bar.Close)
            {
                Key = bar.Date,
                Label = $"{bar.Date} 收盘 {bar.Close:N2}",
                AxisLabel = bar.Date.Length >= 10 ? bar.Date[5..10] : bar.Date
            });
        }

        IntervalChartPoints = points;
        IntervalChartSubtitle = $"{subtitle} · 含前后各 {padding} 个交易日参照";
        HasIntervalChart = true;
    }

    private void ClearIntervalChart(string? message = null)
    {
        IntervalChartPoints = [];
        IntervalChartTitle = "区间曲线";
        IntervalChartSubtitle = message ?? "点击下方表格中的区间行，查看该区间的收盘走势。";
        HasIntervalChart = false;
    }

    private static List<ChartPoint> BuildPricePoints(IReadOnlyList<PriceBar> bars)
    {
        var result = new List<ChartPoint>();
        var start = Math.Max(0, bars.Count - 120);
        for (var i = start; i < bars.Count; i++)
        {
            var bar = bars[i];
            if (!DateTime.TryParse(bar.Date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                date = DateTime.Today;
            result.Add(new ChartPoint(date, bar.Close)
            {
                Key = bar.Date,
                Label = $"{bar.Date} 收盘 {bar.Close:N2}",
                AxisLabel = bar.Date.Length >= 10 ? bar.Date[5..10] : bar.Date
            });
        }

        return result;
    }

    private static string ProfileSourceLabel(string source) => source switch
    {
        "tushare" => "Tushare Pro",
        "akshare" => "akshare",
        "tkshare" => "tkshare",
        "unavailable" => "未获取",
        _ => "—"
    };

    private static string NormalizeCode(string? text)
    {
        var digits = new string((text ?? string.Empty).Where(char.IsDigit).ToArray());
        return digits.Length > 6 ? digits[..6] : digits;
    }

    private static int ParseInt(string? text, int fallback)
        => int.TryParse((text ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : fallback;

    private static double ParseDouble(string? text, double fallback)
        => double.TryParse((text ?? string.Empty).Replace("%", string.Empty).Trim(), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : fallback;
}
