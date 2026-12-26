namespace StockNext.Data.Models;

/// <summary>一根日 K（前复权）。</summary>
public sealed class PriceBar
{
    public string Date { get; set; } = string.Empty;
    public double Open { get; set; }
    public double High { get; set; }
    public double Low { get; set; }
    public double Close { get; set; }
    public double Volume { get; set; }
}

/// <summary>turtle_history.py 的输出（实时前复权日线）。</summary>
public sealed class TurtlePriceSeries
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>tushare / tkshare / akshare / unavailable</summary>
    public string Source { get; set; } = string.Empty;
    public string Adjust { get; set; } = "qfq";
    public string Note { get; set; } = string.Empty;
    public List<PriceBar> Bars { get; set; } = [];
}

public sealed class TurtleRequest
{
    public string Code { get; set; } = string.Empty;
    public double Capital { get; set; } = 1_000_000;
}

/// <summary>加仓计划的一行：第 n 个单位（书中的“头寸单位”）。</summary>
public sealed class TurtlePlanRow
{
    public int Unit { get; set; }
    public string TriggerText { get; set; } = string.Empty;
    public string StopText { get; set; } = string.Empty;
    public string SharesText { get; set; } = string.Empty;
    public string ValueText { get; set; } = string.Empty;
    public string RiskText { get; set; } = string.Empty;
}

/// <summary>系统1 / 系统2 截至最新交易日的状态（由历史回放得到）。</summary>
public sealed class TurtleSystemState
{
    public string Key { get; set; } = "system1";
    public string Name { get; set; } = string.Empty;
    public string EntryRule { get; set; } = string.Empty;
    public string ExitRule { get; set; } = string.Empty;
    public int EntryPeriod { get; set; }
    public int ExitPeriod { get; set; }
    /// <summary>系统1 在跳过 20 日突破时改用 55 日保障性突破；为空仓时下一次实际等待的周期。</summary>
    public int EffectiveEntryPeriod { get; set; }
    /// <summary>下一交易日触发向上突破的价位（过去 N 日最高价 + 最小变动价位）。</summary>
    public double EntryUpper { get; set; }
    /// <summary>过去 N 日最低价。</summary>
    public double EntryLower { get; set; }
    /// <summary>多头退出/止损参考线（过去 ExitPeriod 日最低价）。</summary>
    public double ExitLower { get; set; }
    public bool InPosition { get; set; }
    public int Units { get; set; }
    public double AvgEntry { get; set; }
    public List<double> UnitEntries { get; set; } = [];
    public double CurrentStop { get; set; }
    /// <summary>空仓 / 持有多头 N 单位</summary>
    public string Status { get; set; } = "空仓";
    public string SignalText { get; set; } = string.Empty;
    /// <summary>good / warn / info</summary>
    public string SignalTone { get; set; } = "info";
    public bool LastBreakoutWasWinner { get; set; }
    public string PositionNote { get; set; } = string.Empty;
    /// <summary>系统1 专用：因上一次突破为盈利突破而被忽略时，改用 55 日保障性突破。</summary>
    public bool UsingBackupEntry { get; set; }
}

/// <summary>一笔完整交易（回测结果）。</summary>
public sealed class TurtleTrade
{
    public int No { get; set; }
    public string EntryDate { get; set; } = string.Empty;
    public string ExitDate { get; set; } = string.Empty;
    public double EntryPrice { get; set; }
    public double ExitPrice { get; set; }
    public double EntryN { get; set; }
    public int Units { get; set; }
    /// <summary>该笔交易对账户净值的盈亏百分比（每单位 1N = 账户 1%）。</summary>
    public double PnlPct { get; set; }
    /// <summary>R 乘数：以初始 1 单位 2N 止损（账户 2%）为 1R。</summary>
    public double RMultiple { get; set; }
    public string ExitReason { get; set; } = string.Empty;
    public int HoldingDays { get; set; }
}

public sealed class TurtleEquityPoint
{
    public string Date { get; set; } = string.Empty;
    public double Equity { get; set; }
}

/// <summary>历史回测统计（只做多；规则见 TurtleAnalyzer）。</summary>
public sealed class TurtleBacktest
{
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Trades { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    public double WinRate { get; set; }
    public double AvgWinR { get; set; }
    public double AvgLossR { get; set; }
    public double PayoffRatio { get; set; }
    public double ExpectancyR { get; set; }
    public double ProfitFactor { get; set; }
    public double TotalReturnPct { get; set; }
    public double CagrPct { get; set; }
    public double MaxDrawdownPct { get; set; }
    public double MarRatio { get; set; }
    public double AvgHoldDays { get; set; }
    public double FinalEquity { get; set; }
    public string StartDate { get; set; } = string.Empty;
    public string EndDate { get; set; } = string.Empty;
    public int BarsUsed { get; set; }
    public List<TurtleTrade> RecentTrades { get; set; } = [];
    public List<TurtleEquityPoint> Equity { get; set; } = [];
    public string Assumptions { get; set; } = string.Empty;
}

/// <summary>第十章六个海龟式系统的当前读数。</summary>
public sealed class TurtleSystemReading
{
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Rule { get; set; } = string.Empty;
    public string Signal { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    /// <summary>good / warn / info</summary>
    public string Tone { get; set; } = "info";
}

public sealed class TurtleRuleNote
{
    public string Group { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
}

/// <summary>一只股票的海龟交易法则分析结果；整份 JSON 落入 SQLite。</summary>
public sealed class TurtleAnalysis
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string Adjust { get; set; } = "qfq";
    public DateTime AsOf { get; set; } = DateTime.Now;
    public double Capital { get; set; } = 1_000_000;
    public int BarCount { get; set; }
    public string FirstDate { get; set; } = string.Empty;
    public string LastDate { get; set; } = string.Empty;
    public double LastClose { get; set; }
    public double LastChangePct { get; set; }
    /// <summary>N = ATR(20)：真实波动幅度的 20 日 Wilder 均值（原版法则的 N）。</summary>
    public double N { get; set; }
    public double NPercent { get; set; }
    /// <summary>绝对波动幅度 = N × 每一点数所代表的金额（股票即 1 股）。</summary>
    public double DollarVolatility { get; set; }
    /// <summary>账户的 1%：1 个单位在 1N 价格变动上的风险金额。</summary>
    public double UnitRisk { get; set; }
    public int SharesPerUnit { get; set; }
    public double PositionValuePerUnit { get; set; }
    public string SharesPerUnitText { get; set; } = string.Empty;
    public string MarketState { get; set; } = string.Empty;
    public string MarketStateDetail { get; set; } = string.Empty;
    public TurtleSystemState System1 { get; set; } = new();
    public TurtleSystemState System2 { get; set; } = new();
    /// <summary>计划所依据的系统名称（系统1 或 系统2）。</summary>
    public string PlanSystemName { get; set; } = string.Empty;
    public double PlanBasePrice { get; set; }
    public List<TurtlePlanRow> Plan { get; set; } = [];
    public List<TurtleSystemReading> SixSystems { get; set; } = [];
    public TurtleBacktest BacktestSystem1 { get; set; } = new();
    public TurtleBacktest BacktestSystem2 { get; set; } = new();
    /// <summary>书中的法则与原理摘录（供“法则”页签展示）。</summary>
    public List<TurtleRuleNote> Rules { get; set; } = [];
    public string Verdict { get; set; } = string.Empty;
    /// <summary>good / warn / info</summary>
    public string VerdictTone { get; set; } = "info";
    public string Summary { get; set; } = string.Empty;
    public string Markdown { get; set; } = string.Empty;
}
