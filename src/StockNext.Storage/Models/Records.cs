namespace StockNext.Storage.Models;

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
