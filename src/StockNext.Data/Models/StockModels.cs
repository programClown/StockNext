namespace StockNext.Data.Models;

/// <summary>选股结果 / 行情列表中的一行。</summary>
public sealed class StockQuote
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Sector { get; set; } = string.Empty;
    public double Price { get; set; }
    public double ChangePercent { get; set; }
    public double TurnoverRate { get; set; }
    /// <summary>总市值（亿元）。</summary>
    public double MarketCap { get; set; }
    public double Pe { get; set; }
    public double Rsi14 { get; set; }
    public double VolumeRatio { get; set; }
    public double Ma5 { get; set; }
    public double Ma20 { get; set; }
    public List<string> Signals { get; set; } = [];

    public bool AboveMa20 => Price >= Ma20;
    public string ChangeText => ChangePercent >= 0 ? $"+{ChangePercent:0.00}%" : $"{ChangePercent:0.00}%";
}

public sealed class MarketPoint
{
    public DateTime Date { get; set; }
    public double Close { get; set; }
    public double Volume { get; set; }
}

public sealed class SectorPerformance
{
    public string Name { get; set; } = string.Empty;
    public double ChangePercent { get; set; }
    public string LeaderCode { get; set; } = string.Empty;
    public string LeaderName { get; set; } = string.Empty;
    public double NetInflow { get; set; }
}

public sealed class MarketSnapshot
{
    public DateTime AsOf { get; set; } = DateTime.Now;
    public string Source { get; set; } = string.Empty;
    public string IndexName { get; set; } = "上证指数";
    public string IndexCode { get; set; } = "000001.SH";
    public double IndexValue { get; set; }
    public double IndexChangePercent { get; set; }
    public double Turnover { get; set; }
    public int UpCount { get; set; }
    public int DownCount { get; set; }
    public int FlatCount { get; set; }
    public int LimitUp { get; set; }
    public int LimitDown { get; set; }
    public List<MarketPoint> Trend { get; set; } = [];
    public List<SectorPerformance> HotSectors { get; set; } = [];
    public List<StockQuote> TopGainers { get; set; } = [];
    public List<StockQuote> TopLosers { get; set; } = [];
    public string Note { get; set; } = string.Empty;
}

public sealed class SectorTier
{
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public List<string> Sectors { get; set; } = [];
}

public sealed class SectorLink
{
    public string Source { get; set; } = string.Empty;
    public string Target { get; set; } = string.Empty;
    public double Value { get; set; }
}

public sealed class SectorChain
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public List<SectorTier> Tiers { get; set; } = [];
    public List<SectorLink> Links { get; set; } = [];
    public List<StockQuote> Stocks { get; set; } = [];
    public string Source { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
}

public sealed class StrategyStep
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>universe / sector / price / change / pe / cap / turnover / volume / rsi / ma / keyword / sort / report</summary>
    public string Kind { get; set; } = "universe";
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public Dictionary<string, string> Params { get; set; } = [];
    public double X { get; set; }
    public double Y { get; set; }
    public string? Next { get; set; }
    public string? BranchYes { get; set; }
    public string? BranchNo { get; set; }
}

public sealed class StrategyGraphDto
{
    public List<StrategyStep> Steps { get; set; } = [];
}

public sealed class ScreenRequest
{
    public string Universe { get; set; } = "all";
    public int Limit { get; set; } = 100;
    public List<StrategyStep> Steps { get; set; } = [];
}

public sealed class ScreenResult
{
    public DateTime GeneratedAt { get; set; } = DateTime.Now;
    public string Source { get; set; } = string.Empty;
    public string StrategyName { get; set; } = string.Empty;
    public int Matched { get; set; }
    public int Scanned { get; set; }
    public List<string> Conditions { get; set; } = [];
    public List<StockQuote> Rows { get; set; } = [];
    public string Note { get; set; } = string.Empty;
}

public sealed class PythonEnvelope
{
    public bool Ok { get; set; }
    public string Message { get; set; } = string.Empty;
    public System.Text.Json.JsonElement Data { get; set; }
}

/// <summary>requirements.txt 的一行与当前环境的对照。</summary>
public sealed class PythonDependencyStatus
{
    public string Name { get; set; } = string.Empty;
    public string Requirement { get; set; } = string.Empty;
    public string InstalledVersion { get; set; } = string.Empty;
    /// <summary>ok / outdated / missing / unknown</summary>
    public string State { get; set; } = "unknown";
    public string Message { get; set; } = string.Empty;

    public bool IsOk => State == "ok";
    public bool IsMissing => State == "missing";
    public string StateText => State switch
    {
        "ok" => "已安装",
        "outdated" => "可更新",
        "missing" => "缺失",
        _ => "未知"
    };
}

public sealed class PythonEnvironmentStatus
{
    public bool PythonFound { get; set; }
    public bool VenvReady { get; set; }
    public bool DependenciesReady { get; set; }
    /// <summary>是否使用随程序打包的 CPython（python-embed），不依赖目标机安装 Python。</summary>
    public bool UsingBundledPython { get; set; }
    public string PythonVersion { get; set; } = string.Empty;
    public string PythonPath { get; set; } = string.Empty;
    public string VenvPath { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;

    public bool IsReady => PythonFound && VenvReady && DependenciesReady;
}
