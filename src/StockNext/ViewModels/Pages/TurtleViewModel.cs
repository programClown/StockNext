using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StockNext.Data.Models;
using StockNext.Data.Serialization;
using StockNext.Data.Services;
using StockNext.Services;
using StockNext.Storage.Sqlite;
using StockNext.Storage.Models;
using TKCode.Arc;

namespace StockNext.ViewModels.Pages;

public sealed class TurtleHistoryRow
{
    public TurtleHistoryRow(TurtleRecord record) => Record = record;

    public TurtleRecord Record { get; }
    public string Id => Record.Id;
    public string Title => string.IsNullOrWhiteSpace(Record.Name) || Record.Name == Record.Code
        ? Record.Code
        : $"{Record.Name}（{Record.Code}）";
    public string Subtitle => $"{(Record.Source == "demo" ? "演示数据" : "实时日线")} · 收 {Record.Close:0.00} · {Record.CreatedAt:MM-dd HH:mm}";
    public string VerdictText => string.IsNullOrWhiteSpace(Record.Verdict) ? "—" : Record.Verdict;
    public BadgeTone Tone => VerdictToneOf(Record.Verdict);

    public static BadgeTone VerdictToneOf(string verdict)
    {
        if (verdict.Contains("持仓", StringComparison.Ordinal)) return BadgeTone.Success;
        if (verdict.Contains("突破", StringComparison.Ordinal) && !verdict.Contains("等待", StringComparison.Ordinal)) return BadgeTone.Info;
        if (verdict.Contains("震荡", StringComparison.Ordinal)) return BadgeTone.Warning;
        return BadgeTone.Info;
    }
}

public sealed class TurtleStateVm
{
    public TurtleStateVm(TurtleSystemState state)
    {
        State = state;
        Name = state.Name;
        EntryRule = state.EntryRule;
        ExitRule = state.ExitRule;
        Status = state.Status;
        SignalText = state.SignalText;
        PositionNote = state.PositionNote;
        HasNote = !string.IsNullOrWhiteSpace(state.PositionNote);
        Tone = state.SignalTone switch
        {
            "good" => BadgeTone.Success,
            "warn" => BadgeTone.Warning,
            _ => BadgeTone.Info
        };
        StatusText = state.InPosition ? "持仓" : "空仓";
        Levels = $"触发价 {state.EntryUpper:N2} · 下轨 {state.EntryLower:N2} · 退出线 {state.ExitLower:N2}" +
                 (state.InPosition ? $" · 统一止损 {state.CurrentStop:N2} · 均价 {state.AvgEntry:N2}（{state.Units} 单位）" : string.Empty);
    }

    public TurtleSystemState State { get; }
    public string Name { get; }
    public string EntryRule { get; }
    public string ExitRule { get; }
    public string Status { get; }
    public string StatusText { get; }
    public string SignalText { get; }
    public string PositionNote { get; }
    public bool HasNote { get; }
    public string Levels { get; }
    public BadgeTone Tone { get; }
}

public sealed class TurtleSixVm
{
    public TurtleSixVm(TurtleSystemReading reading)
    {
        Name = reading.Name;
        Rule = reading.Rule;
        Signal = reading.Signal;
        Detail = reading.Detail;
        Tone = reading.Tone switch
        {
            "good" => BadgeTone.Success,
            "warn" => BadgeTone.Warning,
            _ => BadgeTone.Info
        };
    }

    public string Name { get; }
    public string Rule { get; }
    public string Signal { get; }
    public string Detail { get; }
    public BadgeTone Tone { get; }
}

public sealed class TurtleStatVm
{
    public TurtleStatVm(string label, string system1, string system2) => (Label, System1, System2) = (label, system1, system2);
    public string Label { get; }
    public string System1 { get; }
    public string System2 { get; }
}

public sealed class TurtleRuleVm
{
    public TurtleRuleVm(TurtleRuleNote note) => (Group, Title, Text) = (note.Group, note.Title, note.Text);
    public string Group { get; }
    public string Title { get; }
    public string Text { get; }
}

/// <summary>
/// 海龟交易法则：输入股票代码 → 取前复权日线（Python 实时 / 演示回退）→
/// 完全按《海龟交易法则》计算 N、系统1 / 系统2 状态、分批建仓计划、第十章六个系统、历史回测与法则。
/// </summary>
public partial class TurtleViewModel : ObservableObject
{
    private readonly IStockDataService _data;
    private readonly StockDatabase _database;
    private readonly ReportService _reports;
    private readonly ICninfoClient _cninfo;
    private TurtleAnalysis? _analysis;
    private bool _loaded;
    private string? _currentRecordId;
    private bool _suppressHistorySelection;

    public TurtleViewModel(IStockDataService data, StockDatabase database, ReportService reports, ICninfoClient cninfo)
    {
        _data = data;
        _database = database;
        _reports = reports;
        _cninfo = cninfo;
    }

    public ObservableCollection<TurtleHistoryRow> History { get; } = [];

    [ObservableProperty] private TurtleHistoryRow? _selectedHistory;

    partial void OnSelectedHistoryChanged(TurtleHistoryRow? value)
    {
        if (_suppressHistorySelection || value is null || IsBusy)
            return;
        _ = SelectHistoryAsync(value.Id);
    }
    public ObservableCollection<TurtleStateVm> SystemStates { get; } = [];
    public ObservableCollection<DataGridRow> PlanRows { get; } = [];
    public ObservableCollection<TurtleSixVm> SixSystems { get; } = [];
    public ObservableCollection<TurtleStatVm> BacktestStats { get; } = [];
    public ObservableCollection<DataGridRow> TradeRows { get; } = [];
    public ObservableCollection<TurtleRuleVm> RuleRows { get; } = [];

    [ObservableProperty] private string _code = "600519";
    [ObservableProperty] private string _capitalText = "1000000";
    [ObservableProperty] private string _statusText = "输入 A 股代码，按《海龟交易法则》分析当前信号、仓位与历史表现。";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _hasAnalysis;
    [ObservableProperty] private bool _hasHistory;
    [ObservableProperty] private string _activeTab = "plan";
    [ObservableProperty] private string _backtestTab = "system2";
    [ObservableProperty] private string _headerTitle = string.Empty;
    [ObservableProperty] private string _headerSubtitle = string.Empty;
    [ObservableProperty] private string _verdictText = string.Empty;
    [ObservableProperty] private string _summaryText = string.Empty;
    [ObservableProperty] private string _sourceText = string.Empty;
    [ObservableProperty] private string _capitalHint = string.Empty;
    [ObservableProperty] private string _planTitle = string.Empty;
    [ObservableProperty] private string _treeRuleText = string.Empty;
    [ObservableProperty] private BadgeTone _verdictTone = BadgeTone.Info;

    // KPI
    [ObservableProperty] private double _closeValue;
    [ObservableProperty] private string _closeContext = "最新收盘";
    [ObservableProperty] private double _nValue;
    [ObservableProperty] private string _nContext = "N = ATR(20)";
    [ObservableProperty] private double _unitSharesValue;
    [ObservableProperty] private string _unitSharesContext = "1 个单位股数";
    [ObservableProperty] private double _breakoutValue;
    [ObservableProperty] private string _breakoutContext = "系统1 向上突破触发价";
    [ObservableProperty] private IReadOnlyList<ChartPoint> _equityPoints = [];

    public bool IsPlanTab => ActiveTab == "plan";
    public bool IsSystemsTab => ActiveTab == "systems";
    public bool IsBacktestTab => ActiveTab == "backtest";
    public bool IsRulesTab => ActiveTab == "rules";
    public bool IsSystem1Backtest => BacktestTab == "system1";
    public bool IsSystem2Backtest => BacktestTab == "system2";

    partial void OnActiveTabChanged(string value)
    {
        OnPropertyChanged(nameof(IsPlanTab));
        OnPropertyChanged(nameof(IsSystemsTab));
        OnPropertyChanged(nameof(IsBacktestTab));
        OnPropertyChanged(nameof(IsRulesTab));
    }

    partial void OnBacktestTabChanged(string value)
    {
        OnPropertyChanged(nameof(IsSystem1Backtest));
        OnPropertyChanged(nameof(IsSystem2Backtest));
        if (_analysis is not null)
            UpdateBacktestView(_analysis);
    }

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        if (_loaded)
            return;
        _loaded = true;
        await LoadHistoryAsync(ct).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task AnalyzeAsync()
    {
        if (IsBusy)
            return;

        var code = NormalizeCode(Code);
        if (code.Length != 6)
        {
            StatusText = "请输入 6 位 A 股代码，例如 600519。";
            return;
        }

        var capital = ParseCapital(CapitalText);
        try
        {
            IsBusy = true;
            StatusText = $"正在获取 {code} 前复权日线并按海龟法则计算 N、通道与回测…";
            var series = await _data.GetTurtleSeriesAsync(code).ConfigureAwait(true);
            if (string.IsNullOrWhiteSpace(series.Name) || series.Name == code)
            {
                // 行情接口只给代码时，用巨潮的证券简称补全名称（失败不影响分析）。
                try
                {
                    var info = await _cninfo.ResolveStockAsync(code).ConfigureAwait(true);
                    if (!string.IsNullOrWhiteSpace(info.Name))
                        series.Name = info.Name;
                }
                catch (Exception ex)
                {
                    AppLog.Write("turtle name lookup skipped " + ex.Message);
                }
            }

            var analysis = await Task.Run(() => TurtleAnalyzer.Analyze(series, capital)).ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(series.Note) && series.Source == "demo")
                analysis.Summary += " " + series.Note;

            var record = new TurtleRecord
            {
                Code = analysis.Code,
                Name = analysis.Name,
                Source = analysis.Source,
                AsOf = analysis.AsOf.ToString("yyyy-MM-dd HH:mm"),
                Close = analysis.LastClose,
                NValue = analysis.N,
                Verdict = analysis.Verdict,
                Summary = analysis.Summary,
                AnalysisJson = JsonSerializer.Serialize(analysis, StockJsonContext.Default.TurtleAnalysis),
                CreatedAt = DateTime.Now
            };
            await _database.AddTurtleAnalysisAsync(record).ConfigureAwait(true);
            _currentRecordId = record.Id;
            try
            {
                await _reports.SaveTurtleAsync(analysis).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                AppLog.Write("turtle report save failed " + ex);
            }

            Apply(analysis);
            await LoadHistoryAsync().ConfigureAwait(true);
            MarkSelected(record.Id);
            StatusText = $"已完成并保存：{analysis.Summary}";
        }
        catch (Exception ex)
        {
            StatusText = $"分析失败：{ex.Message}";
            AppLog.Write("turtle analyze failed " + ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SelectHistoryAsync(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || IsBusy)
            return;
        try
        {
            IsBusy = true;
            StatusText = "正在读取已保存的海龟分析…";
            var record = await _database.GetTurtleAnalysisAsync(id).ConfigureAwait(true);
            if (record is null)
            {
                StatusText = "该记录已不存在。";
                return;
            }

            var analysis = JsonSerializer.Deserialize(record.AnalysisJson, StockJsonContext.Default.TurtleAnalysis);
            if (analysis is null)
            {
                StatusText = "保存的分析数据无法解析。";
                return;
            }

            Code = analysis.Code;
            CapitalText = analysis.Capital.ToString("0", CultureInfo.InvariantCulture);
            _currentRecordId = record.Id;
            Apply(analysis);
            MarkSelected(record.Id);
            StatusText = $"已载入历史分析：{record.Name}（{record.Code}）· {record.CreatedAt:yyyy-MM-dd HH:mm}";
        }
        catch (Exception ex)
        {
            StatusText = $"读取失败：{ex.Message}";
            AppLog.Write("turtle history load failed " + ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteHistoryAsync(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;
        try
        {
            await _database.DeleteTurtleAnalysisAsync(id).ConfigureAwait(true);
            if (_currentRecordId == id)
            {
                _currentRecordId = null;
                _analysis = null;
                HasAnalysis = false;
            }

            await LoadHistoryAsync().ConfigureAwait(true);
            StatusText = "已删除这条海龟分析记录。";
        }
        catch (Exception ex)
        {
            StatusText = $"删除失败：{ex.Message}";
        }
    }

    private async Task LoadHistoryAsync(CancellationToken ct = default)
    {
        _suppressHistorySelection = true;
        try
        {
            History.Clear();
            foreach (var record in await _database.ListTurtleAnalysesAsync(ct).ConfigureAwait(true))
                History.Add(new TurtleHistoryRow(record));
            HasHistory = History.Count > 0;
            SelectedHistory = _currentRecordId is null
                ? null
                : History.FirstOrDefault(row => row.Id == _currentRecordId);
        }
        finally
        {
            _suppressHistorySelection = false;
        }
    }

    private void MarkSelected(string id)
    {
        _suppressHistorySelection = true;
        try
        {
            SelectedHistory = History.FirstOrDefault(row => row.Id == id);
        }
        finally
        {
            _suppressHistorySelection = false;
        }
    }

    private void Apply(TurtleAnalysis a)
    {
        _analysis = a;
        HasAnalysis = true;
        ActiveTab = "plan";
        BacktestTab = "system2";

        HeaderTitle = $"{a.Name}（{a.Code}）";
        var sourceLabel = a.Source == "demo"
            ? "内置演示日线（Python 未就绪或接口限流）"
            : a.Source.Contains("tushare", StringComparison.OrdinalIgnoreCase)
                ? $"Tushare Pro 前复权日线（{a.Adjust}）"
                : $"实时行情（{a.Source}，{a.Adjust}）";
        HeaderSubtitle = $"{sourceLabel} · {a.FirstDate} ～ {a.LastDate} · {a.BarCount} 根日 K · 账户 {a.Capital:N0} 元";
        VerdictText = a.Verdict;
        VerdictTone = a.VerdictTone switch
        {
            "good" => BadgeTone.Success,
            "warn" => BadgeTone.Warning,
            _ => BadgeTone.Info
        };
        SummaryText = a.Summary;
        SourceText = a.Source == "demo" ? "演示数据" : "实时数据";
        CapitalHint = $"市场状态：{a.MarketState}（{a.MarketStateDetail}）；1N 价格变动 = 账户 1% = {a.UnitRisk:N0} 元；每单位 {a.SharesPerUnitText}，市值约 {a.PositionValuePerUnit:N0} 元。";

        CloseValue = a.LastClose;
        CloseContext = $"最新收盘 · {a.LastChangePct:+0.00;-0.00;0.00}%（{a.LastDate}）";
        NValue = a.N;
        NContext = $"N = ATR(20) · 占股价 {a.NPercent:0.00}%";
        UnitSharesValue = a.SharesPerUnit;
        UnitSharesContext = $"1 个单位股数 · {a.SharesPerUnitText}";
        BreakoutValue = a.System1.EntryUpper;
        BreakoutContext = $"系统1 向上突破触发价（{a.System1.EffectiveEntryPeriod} 日高 + 0.01）";

        SystemStates.Clear();
        SystemStates.Add(new TurtleStateVm(a.System1));
        SystemStates.Add(new TurtleStateVm(a.System2));

        PlanRows.Clear();
        foreach (var p in a.Plan)
        {
            PlanRows.Add(new DataGridRow($"U{p.Unit}")
            {
                { "unit", $"第 {p.Unit} 单位" },
                { "trigger", p.TriggerText },
                { "stop", p.StopText },
                { "shares", p.SharesText },
                { "value", p.ValueText },
                { "risk", p.RiskText }
            });
        }

        PlanTitle = $"分批建仓计划 · {a.PlanSystemName}（触发价 {a.PlanBasePrice:N2} 起，每 0.5N 加仓，最多 4 个单位；加仓后统一止损上移至最新单位 − 2N）";
        TreeRuleText = "原文：海龟们首先在突破点建立 1 个单位的头寸，然后按 1/2N 的价格间隔一步一步扩大头寸，一直到头寸规模达到上限（单个市场 4 个单位）。";

        SixSystems.Clear();
        foreach (var reading in a.SixSystems)
            SixSystems.Add(new TurtleSixVm(reading));

        RuleRows.Clear();
        foreach (var rule in a.Rules)
            RuleRows.Add(new TurtleRuleVm(rule));

        UpdateBacktestView(a);
        StatusText = a.Summary;
    }

    private void UpdateBacktestView(TurtleAnalysis a)
    {
        var bt1 = a.BacktestSystem1;
        var bt2 = a.BacktestSystem2;
        var pct = CultureInfo.InvariantCulture;

        BacktestStats.Clear();
        BacktestStats.Add(new TurtleStatVm("交易次数", $"{bt1.Trades}", $"{bt2.Trades}"));
        BacktestStats.Add(new TurtleStatVm("胜率", $"{bt1.WinRate:0.0}%（{bt1.Wins} 胜 / {bt1.Losses} 负）", $"{bt2.WinRate:0.0}%（{bt2.Wins} 胜 / {bt2.Losses} 负）"));
        BacktestStats.Add(new TurtleStatVm("平均盈利（R）", $"+{bt1.AvgWinR:0.00} R", $"+{bt2.AvgWinR:0.00} R"));
        BacktestStats.Add(new TurtleStatVm("平均亏损（R）", $"{bt1.AvgLossR:0.00} R", $"{bt2.AvgLossR:0.00} R"));
        BacktestStats.Add(new TurtleStatVm("期望值（R / 每笔）", $"{bt1.ExpectancyR:+0.00;-0.00;0.00} R", $"{bt2.ExpectancyR:+0.00;-0.00;0.00} R"));
        BacktestStats.Add(new TurtleStatVm("盈亏比 / 盈利因子", $"{bt1.PayoffRatio:0.00} / {bt1.ProfitFactor:0.00}", $"{bt2.PayoffRatio:0.00} / {bt2.ProfitFactor:0.00}"));
        BacktestStats.Add(new TurtleStatVm("累计收益", $"{bt1.TotalReturnPct:+0.0;-0.0;0.0}%", $"{bt2.TotalReturnPct:+0.0;-0.0;0.0}%"));
        BacktestStats.Add(new TurtleStatVm("年化 CAGR", $"{bt1.CagrPct:+0.0;-0.0;0.0}%", $"{bt2.CagrPct:+0.0;-0.0;0.0}%"));
        BacktestStats.Add(new TurtleStatVm("最大衰落", $"{bt1.MaxDrawdownPct:0.0}%", $"{bt2.MaxDrawdownPct:0.0}%"));
        BacktestStats.Add(new TurtleStatVm("MAR 比率（CAGR ÷ 最大衰落）", $"{bt1.MarRatio:0.00}", $"{bt2.MarRatio:0.00}"));
        BacktestStats.Add(new TurtleStatVm("平均持有天数", $"{bt1.AvgHoldDays:0.0}", $"{bt2.AvgHoldDays:0.0}"));
        BacktestStats.Add(new TurtleStatVm("回测区间 / K 线数", $"{bt1.StartDate} ～ {bt1.EndDate} / {bt1.BarsUsed}", $"{bt2.StartDate} ～ {bt2.EndDate} / {bt2.BarsUsed}"));

        var selected = BacktestTab == "system1" ? bt1 : bt2;
        var points = new List<ChartPoint>();
        foreach (var p in selected.Equity)
        {
            if (!DateTime.TryParse(p.Date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                date = DateTime.Today;
            points.Add(new ChartPoint(date, p.Equity)
            {
                Key = p.Date,
                Label = $"{p.Date} 净值 {p.Equity:0.0}",
                AxisLabel = p.Date.Length >= 10 ? p.Date[5..10] : p.Date
            });
        }

        EquityPoints = points;

        TradeRows.Clear();
        foreach (var t in selected.RecentTrades.AsEnumerable().Reverse())
        {
            TradeRows.Add(new DataGridRow($"T{t.No}")
            {
                { "no", $"#{t.No}" },
                { "entry", t.EntryDate },
                { "exit", t.ExitDate },
                { "entryPrice", t.EntryPrice.ToString("N2", pct) },
                { "exitPrice", t.ExitPrice.ToString("N2", pct) },
                { "n", t.EntryN.ToString("N2", pct) },
                { "units", t.Units.ToString() },
                { "pnl", (decimal)t.PnlPct },
                { "r", (decimal)t.RMultiple },
                { "hold", $"{t.HoldingDays} 天" },
                { "reason", t.ExitReason }
            });
        }
    }

    private static string NormalizeCode(string? text)
    {
        var digits = new string((text ?? string.Empty).Where(char.IsDigit).ToArray());
        return digits.Length > 6 ? digits[..6] : digits;
    }

    private static double ParseCapital(string? text)
    {
        var digits = (text ?? string.Empty).Replace(",", string.Empty).Trim();
        return double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value > 0
            ? Math.Min(value, 1e12)
            : 1_000_000;
    }
}
