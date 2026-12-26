namespace StockNext.Data.Models;

/// <summary>F10 简况的一条字段（键值对，界面与报告按顺序展示）。</summary>
public sealed class ProfileFact
{
    public string Label { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

/// <summary>
/// 个股 F10 简况：由 stock_profile.py 从 Tushare（stock_basic / daily_basic / stock_company）
/// 或 akshare（stock_individual_info_em）拉取；接口失败时 Source=unavailable，不生成演示数据。
/// </summary>
public sealed class StockF10Profile
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Industry { get; set; } = string.Empty;
    public string Area { get; set; } = string.Empty;
    /// <summary>主板 / 创业板 / 科创板 / 北交所</summary>
    public string Market { get; set; } = string.Empty;
    public string Exchange { get; set; } = string.Empty;
    public string ListDate { get; set; } = string.Empty;
    public double LatestPrice { get; set; }
    public double ChangePercent { get; set; }
    public double PeTtm { get; set; }
    public double Pb { get; set; }
    /// <summary>总市值（亿元）。</summary>
    public double TotalMarketCap { get; set; }
    /// <summary>流通市值（亿元）。</summary>
    public double FloatMarketCap { get; set; }
    /// <summary>总股本（亿股）。</summary>
    public double TotalShares { get; set; }
    /// <summary>流通股本（亿股）。</summary>
    public double FloatShares { get; set; }
    public double TurnoverRate { get; set; }
    public string MainBusiness { get; set; } = string.Empty;
    public string BusinessScope { get; set; } = string.Empty;
    public string Website { get; set; } = string.Empty;
    public string RegCapital { get; set; } = string.Empty;
    public string SetupDate { get; set; } = string.Empty;
    public string Employees { get; set; } = string.Empty;
    public string ChairMan { get; set; } = string.Empty;
    public string Manager { get; set; } = string.Empty;
    /// <summary>tushare / akshare / tkshare / unavailable</summary>
    public string Source { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
}

/// <summary>一个极值点（历史最低 / 最高）与当前价的相对位置。</summary>
public sealed class PriceExtreme
{
    public string Label { get; set; } = string.Empty;
    public double Price { get; set; }
    public string Date { get; set; } = string.Empty;
    /// <summary>最新收盘相对该极值的涨跌幅（%）：最低点为正，最高点为负。</summary>
    public double FromNowPct { get; set; }
}

/// <summary>一段连续上涨或连续下跌（按收盘价逐日比较）。</summary>
public sealed class PriceStreak
{
    /// <summary>up / down</summary>
    public string Kind { get; set; } = "up";
    public int Days { get; set; }
    public string StartDate { get; set; } = string.Empty;
    public string EndDate { get; set; } = string.Empty;
    /// <summary>起点前一交易日收盘价（连涨 / 连跌的基准价）。</summary>
    public double StartPrice { get; set; }
    public double EndPrice { get; set; }
    public double ChangePct { get; set; }
    /// <summary>这段连续走势是否延续到最新交易日。</summary>
    public bool IsCurrent { get; set; }
}

/// <summary>一段横盘：连续若干交易日收盘价落在窄幅区间内。</summary>
public sealed class FlatRange
{
    public string StartDate { get; set; } = string.Empty;
    public string EndDate { get; set; } = string.Empty;
    public int Days { get; set; }
    public double Low { get; set; }
    public double High { get; set; }
    public double Center { get; set; }
    /// <summary>区间振幅 =（最高收盘 − 最低收盘）÷ 最低收盘。</summary>
    public double AmplitudePct { get; set; }
    public double AvgVolume { get; set; }
    public bool IsCurrent { get; set; }
}

/// <summary>一段低位横盘：价格处于历史低分位、振幅收窄并持续数月。</summary>
public sealed class LowBaseRange
{
    public string StartDate { get; set; } = string.Empty;
    public string EndDate { get; set; } = string.Empty;
    public int Days { get; set; }
    /// <summary>按自然日折算的月数（天数 ÷ 30.44）。</summary>
    public double Months { get; set; }
    public double Low { get; set; }
    public double High { get; set; }
    public double AvgPrice { get; set; }
    public double AmplitudePct { get; set; }
    /// <summary>区间均价在全部历史收盘中的分位（0–100）。</summary>
    public double Percentile { get; set; }
    public bool IsCurrent { get; set; }
}

/// <summary>近 n 年的股价低位区间：区间最低 / 最高与当前所处位置。</summary>
public sealed class YearLowRange
{
    /// <summary>回看年数 n（1 / 3 / 5 / 自定义）。</summary>
    public int Years { get; set; }
    public string Label { get; set; } = string.Empty;
    public string StartDate { get; set; } = string.Empty;
    public string EndDate { get; set; } = string.Empty;
    public int Bars { get; set; }
    public double LowClose { get; set; }
    public string LowCloseDate { get; set; } = string.Empty;
    /// <summary>区间盘中最低价。</summary>
    public double LowPrice { get; set; }
    public string LowPriceDate { get; set; } = string.Empty;
    public double HighClose { get; set; }
    public string HighCloseDate { get; set; } = string.Empty;
    /// <summary>最新收盘在区间收盘分布中的分位（0–100）。</summary>
    public double CurrentPercentile { get; set; }
    /// <summary>最新收盘相对区间最低收盘的涨幅（%）。</summary>
    public double FromLowPct { get; set; }
    /// <summary>最新收盘相对区间最高收盘的涨跌幅（%）。</summary>
    public double FromHighPct { get; set; }
    /// <summary>当前是否处于近 n 年低位（区间分位 ≤ 20%）。</summary>
    public bool InLowZone { get; set; }
}

/// <summary>成交密集区（成交量分布的前几档）。</summary>
public sealed class PriceLevel
{
    public string PriceRange { get; set; } = string.Empty;
    public double Low { get; set; }
    public double High { get; set; }
    public double Center { get; set; }
    public double VolumeSharePct { get; set; }
    /// <summary>最新价相对区间中心的涨跌幅（%）。</summary>
    public double DistancePct { get; set; }
    /// <summary>压力 / 支撑</summary>
    public string Role { get; set; } = string.Empty;
}

/// <summary>通用指标行（标签 / 数值 / 备注），供「高低点与区间」页签展示。</summary>
public sealed class ProfileStat
{
    public string Label { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
}

/// <summary>个股档案分析的可调参数（均由界面输入，可在报告里复现）。</summary>
public sealed class ProfileOptions
{
    /// <summary>连续上涨 / 下跌的最少天数 n。</summary>
    public int StreakMinDays { get; set; } = 3;
    /// <summary>横盘的最少交易日数。</summary>
    public int FlatMinDays { get; set; } = 10;
    /// <summary>横盘区间最大振幅（%）。</summary>
    public double FlatAmplitudePct { get; set; } = 5;
    /// <summary>低位横盘的最少月数。</summary>
    public int LowBaseMinMonths { get; set; } = 6;
    /// <summary>低位横盘区间最大振幅（%）。</summary>
    public double LowBaseAmplitudePct { get; set; } = 20;
    /// <summary>低位判定：区间均价在全部历史收盘中的分位上限（%）。</summary>
    public double LowBaseMaxPercentile { get; set; } = 35;
    /// <summary>「近 n 年股价低位」的 n（年）：界面可调，报告默认同时给出近 1 / 3 / 5 年与近 n 年。</summary>
    public int NearYears { get; set; } = 3;
}

/// <summary>一只股票的 F10 简况 + 走势形态分析结果；整份 JSON 落入 SQLite。</summary>
public sealed class ProfileAnalysis
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string Adjust { get; set; } = "qfq";
    public DateTime AsOf { get; set; } = DateTime.Now;
    public int BarCount { get; set; }
    public string FirstDate { get; set; } = string.Empty;
    public string LastDate { get; set; } = string.Empty;
    public double LastClose { get; set; }
    public double LastChangePct { get; set; }
    public StockF10Profile Profile { get; set; } = new();
    public ProfileOptions Options { get; set; } = new();
    /// <summary>F10 简况条目（已格式化为可展示文本）。</summary>
    public List<ProfileFact> Facts { get; set; } = [];

    // ---- 极值 ----
    public PriceExtreme LowestClose { get; set; } = new();
    public PriceExtreme LowestLow { get; set; } = new();
    public PriceExtreme HighestClose { get; set; } = new();
    public PriceExtreme HighestHigh { get; set; } = new();
    /// <summary>当前收盘在全部历史收盘中的分位（0–100）。</summary>
    public double HistoricPercentile { get; set; }
    /// <summary>当前收盘在历史最低–最高区间内的位置（0–100）。</summary>
    public double RangePosition { get; set; }

    // ---- 区间表现 ----
    public double Return20Pct { get; set; }
    public double Return60Pct { get; set; }
    public double Return120Pct { get; set; }
    public double Return250Pct { get; set; }
    public double AnnualVolatilityPct { get; set; }
    public double MaxDailyGainPct { get; set; }
    public string MaxDailyGainDate { get; set; } = string.Empty;
    public double MaxDailyLossPct { get; set; }
    public string MaxDailyLossDate { get; set; } = string.Empty;
    /// <summary>历史最大回撤（%，正数表示回撤幅度）。</summary>
    public double MaxDrawdownPct { get; set; }
    public string MaxDrawdownPeakDate { get; set; } = string.Empty;
    public string MaxDrawdownTroughDate { get; set; } = string.Empty;
    public double Low52Week { get; set; }
    public double High52Week { get; set; }
    public double Ma20 { get; set; }
    public double Ma60 { get; set; }
    public double Ma120 { get; set; }
    public double Ma250 { get; set; }
    /// <summary>最近 250 个交易日内收盘创 250 日新高的次数。</summary>
    public int NewHighCount250 { get; set; }
    /// <summary>当前连续上涨 / 下跌天数（0 表示最新一日未延续）。</summary>
    public int CurrentStreakDays { get; set; }
    public string CurrentStreakKind { get; set; } = string.Empty;
    /// <summary>当前连续横盘天数（最新一日所在的横盘区间长度，1 表示不构成横盘）。</summary>
    public int CurrentFlatDays { get; set; }

    public List<PriceStreak> Streaks { get; set; } = [];
    public List<FlatRange> FlatRanges { get; set; } = [];
    public List<LowBaseRange> LowBases { get; set; } = [];
    public List<PriceLevel> Levels { get; set; } = [];
    /// <summary>近 1 / 3 / 5 年与近 n 年的股价低位区间。</summary>
    public List<YearLowRange> YearLows { get; set; } = [];
    public List<ProfileStat> Stats { get; set; } = [];
    /// <summary>最近 120 根日线（供界面画价格曲线，历史回看也能还原）。</summary>
    public List<PriceBar> RecentBars { get; set; } = [];
    /// <summary>全量日线（供连涨连跌 / 横盘 / 低位横盘等区间的曲线图与弹出查看使用）。</summary>
    public List<PriceBar> HistoryBars { get; set; } = [];

    public string Verdict { get; set; } = string.Empty;
    /// <summary>good / warn / info</summary>
    public string VerdictTone { get; set; } = "info";
    public string Summary { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public string Markdown { get; set; } = string.Empty;
}
