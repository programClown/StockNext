namespace StockNext.Data.Models;

using System.Text.Json.Serialization;

/// <summary>板块资金流（由全市场个股资金流按行业聚合；金额单位：亿元）。</summary>
public sealed class FundFlowSector
{
    public string Name { get; set; } = string.Empty;
    public double ChangePercent { get; set; }
    public double Inflow { get; set; }
    public double Outflow { get; set; }
    public double Net { get; set; }
    public double MainNet { get; set; }
    public double Amount { get; set; }
    public double NetRatioPct { get; set; }
    public int StockCount { get; set; }
    public string LeaderCode { get; set; } = string.Empty;
    public string LeaderName { get; set; } = string.Empty;
    public double LeaderChangePercent { get; set; }
    public double LeaderNet { get; set; }
}

/// <summary>个股资金流（金额单位：亿元）。</summary>
public sealed class FundFlowStock
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Sector { get; set; } = string.Empty;
    public double Price { get; set; }
    public double ChangePercent { get; set; }
    public double Inflow { get; set; }
    public double Outflow { get; set; }
    public double Net { get; set; }
    public double MainNet { get; set; }
    public double Amount { get; set; }
    public double NetRatioPct { get; set; }
}

/// <summary>某交易日的资金流向快照（板块 + 个股）。</summary>
public sealed class FundFlowSnapshot
{
    public string AsOf { get; set; } = string.Empty;
    public string TradeDate { get; set; } = string.Empty;
    public bool IsTradingDay { get; set; }
    public string Source { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public int StockCount { get; set; }
    public double Inflow { get; set; }
    public double Outflow { get; set; }
    public double Net { get; set; }
    public double MainNet { get; set; }
    public List<FundFlowSector> Sectors { get; set; } = [];
    public List<FundFlowStock> Stocks { get; set; } = [];

    [JsonIgnore]
    public bool Unavailable => Source == "unavailable";
}

public sealed class MarketNewsRequest
{
    public List<string> Sectors { get; set; } = [];
    public int Days { get; set; } = 7;
}

/// <summary>新闻条目（带原文链接）。</summary>
public sealed class NewsItem
{
    public string Title { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string PublishedAt { get; set; } = string.Empty;
    /// <summary>policy / market / sector</summary>
    public string Category { get; set; } = "market";
    public string Sector { get; set; } = string.Empty;
}

/// <summary>过去一周（含今天）的财经舆论与宏观政策新闻集合。</summary>
public sealed class MarketNewsResult
{
    public string FetchedAt { get; set; } = string.Empty;
    public string WindowStart { get; set; } = string.Empty;
    public string WindowEnd { get; set; } = string.Empty;
    public int Days { get; set; } = 7;
    public List<string> FocusSectors { get; set; } = [];
    public string Note { get; set; } = string.Empty;
    public List<NewsItem> Items { get; set; } = [];
}

/// <summary>AI 对资金流 + 舆论/政策的分析结果（JSON 输出）。</summary>
public sealed class FundFlowAnalysisRaw
{
    public string Sentiment { get; set; } = string.Empty;
    public string SentimentSummary { get; set; } = string.Empty;
    public string MacroPolicy { get; set; } = string.Empty;
    public string MarketFocus { get; set; } = string.Empty;
    public string FlowView { get; set; } = string.Empty;
    public string Risks { get; set; } = string.Empty;
    public List<AnalysisCitationRaw> Citations { get; set; } = [];
}

public sealed class AnalysisCitationRaw
{
    public int News { get; set; }
    public string Reason { get; set; } = string.Empty;
}
