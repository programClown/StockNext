namespace StockNext.Storage.Models;

/// <summary>本地保存的 Tushare Token 记录（数据目录 tushare.json）。</summary>
public sealed class TushareTokenRecord
{
    public string Token { get; set; } = string.Empty;
    public DateTime SavedAt { get; set; } = DateTime.Now;
    public string Note { get; set; } = "Tushare Pro token（本地保存，不会上传到别处）";
}

/// <summary>一条保存的策略（脑图工作流的持久化形式）。</summary>
public sealed class StrategyRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "未命名策略";
    public string Description { get; set; } = string.Empty;

    /// <summary>WorkflowCanvas 的节点与连线（JSON）。</summary>
    public string GraphJson { get; set; } = "{}";

    /// <summary>结构化步骤参数（JSON），供选股引擎读取。</summary>
    public string StepsJson { get; set; } = "[]";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}

/// <summary>一份报告。</summary>
public sealed class ReportRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "未命名报告";
    public string Kind { get; set; } = "market";
    public string Summary { get; set; } = string.Empty;
    public string Markdown { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>一次脚本 / 选股运行的记录。</summary>
public sealed class RunRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Kind { get; set; } = "screen";
    public string Title { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public string ResultJson { get; set; } = "{}";
    public string Status { get; set; } = "done";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>自选股。</summary>
public sealed class WatchItem
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public DateTime AddedAt { get; set; } = DateTime.Now;
}

/// <summary>一份已解析并保存的财报（按《手把手教你读财报》的框架提取）。</summary>
public sealed class FilingRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string StockCode { get; set; } = string.Empty;
    public string StockName { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ReportType { get; set; } = string.Empty;
    public string Period { get; set; } = string.Empty;
    /// <summary>local / cninfo</summary>
    public string Source { get; set; } = "local";
    public string SourceUrl { get; set; } = string.Empty;
    public string LocalPath { get; set; } = string.Empty;
    public string FileHash { get; set; } = string.Empty;
    public int PageCount { get; set; }
    public string Verdict { get; set; } = string.Empty;
    public int Score { get; set; }
    public string Summary { get; set; } = string.Empty;
    /// <summary>FilingAnalysis 的 JSON（camelCase）。</summary>
    public string AnalysisJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>一次海龟交易法则分析（按《海龟交易法则》原版法则 + 第十章系统）。</summary>
public sealed class TurtleRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string AsOf { get; set; } = string.Empty;
    public double Close { get; set; }
    public double NValue { get; set; }
    public string Verdict { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    /// <summary>TurtleAnalysis 的 JSON（camelCase）。</summary>
    public string AnalysisJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>一次个股档案分析（F10 简况 + 走势形态）落库记录。</summary>
public sealed class ProfileRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string AsOf { get; set; } = string.Empty;
    public double Close { get; set; }
    public string Verdict { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    /// <summary>ProfileAnalysis 的 JSON（camelCase）。</summary>
    public string AnalysisJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

/// <summary>一次 AI 策略对话：自然语言想法、模型回复与生成的策略步骤。</summary>
public sealed class AiIdeaRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Prompt { get; set; } = string.Empty;
    public string Reply { get; set; } = string.Empty;
    public string PlanJson { get; set; } = "{}";
    public string StrategyId { get; set; } = string.Empty;
    public string Source { get; set; } = "local";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}
