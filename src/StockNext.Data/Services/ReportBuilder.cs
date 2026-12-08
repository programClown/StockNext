using System.Globalization;
using System.Text;
using StockNext.Data.Models;

namespace StockNext.Data.Services;

/// <summary>把行情 / 选股 / 板块结果渲染成一份可保存、可导出的 Markdown 报告。</summary>
public static class ReportBuilder
{
    private static readonly CultureInfo Cn = CultureInfo.GetCultureInfo("zh-CN");

    public static (string Title, string Summary, string Markdown) MarketReport(MarketSnapshot snapshot)
    {
        var md = new StringBuilder();
        md.AppendLine($"# 市场复盘 · {snapshot.AsOf:yyyy-MM-dd HH:mm}");
        md.AppendLine();
        md.AppendLine($"> 数据来源：{(snapshot.Source == "demo" ? "内置演示数据" : "Python 实时行情")} · 生成时间 {snapshot.AsOf:yyyy-MM-dd HH:mm}");
        md.AppendLine();
        md.AppendLine("## 指数与情绪");
        md.AppendLine();
        md.AppendLine("| 指标 | 数值 |");
        md.AppendLine("|---|---|");
        md.AppendLine($"| {snapshot.IndexName} | {snapshot.IndexValue:N2}（{Signed(snapshot.IndexChangePercent)}%） |");
        md.AppendLine($"| 两市成交额 | {snapshot.Turnover:N0} 亿元 |");
        md.AppendLine($"| 上涨 / 下跌 / 平盘 | {snapshot.UpCount} / {snapshot.DownCount} / {snapshot.FlatCount} |");
        md.AppendLine($"| 涨停 / 跌停 | {snapshot.LimitUp} / {snapshot.LimitDown} |");
        md.AppendLine();

        if (snapshot.Trend.Count > 0)
        {
            var first = snapshot.Trend[0].Close;
            var last = snapshot.Trend[^1].Close;
            var days = snapshot.Trend.Count;
            md.AppendLine("## 趋势读数");
            md.AppendLine();
            md.AppendLine($"近 {days} 个交易日指数从 {first:N2} 走到 {last:N2}，区间涨跌 **{Signed((last / first - 1) * 100)}%**。");
            md.AppendLine();
        }

        md.AppendLine("## 强势板块");
        md.AppendLine();
        md.AppendLine("| 板块 | 涨跌幅 | 领涨股 | 净流入(亿元) |");
        md.AppendLine("|---|---:|---|---:|");
        foreach (var sector in snapshot.HotSectors)
            md.AppendLine($"| {sector.Name} | {Signed(sector.ChangePercent)}% | {sector.LeaderName}（{sector.LeaderCode}） | {sector.NetInflow:N1} |");
        md.AppendLine();

        md.AppendLine("## 涨幅榜");
        md.AppendLine();
        md.AppendLine(StockTable(snapshot.TopGainers));
        md.AppendLine();

        md.AppendLine("## 跌幅榜");
        md.AppendLine();
        md.AppendLine(StockTable(snapshot.TopLosers));
        md.AppendLine();

        md.AppendLine("## 结论");
        md.AppendLine();
        var breadth = snapshot.UpCount - snapshot.DownCount;
        md.AppendLine(breadth >= 0
            ? $"- 市场赚钱效应偏正面，上涨家数多于下跌 {breadth} 家，可关注强势板块中的低位补涨。"
            : $"- 下跌家数多于上涨 {Math.Abs(breadth)} 家，仓位宜收敛，等待缩量企稳或主线重新聚集。");
        md.AppendLine($"- 领涨方向：{string.Join("、", snapshot.HotSectors.Take(3).Select(s => s.Name))}；若次日持续放量，可作为短线主线跟踪。");
        md.AppendLine("- 本报告由规则引擎生成，不构成投资建议；交易前请自行复核数据与风险。");
        md.AppendLine();

        var title = $"市场复盘 {snapshot.AsOf:MM-dd HH:mm}";
        var summary = $"{snapshot.IndexName} {snapshot.IndexValue:N0}（{Signed(snapshot.IndexChangePercent)}%），领涨 {snapshot.HotSectors.FirstOrDefault()?.Name ?? "—"}";
        return (title, summary, md.ToString());
    }

    public static (string Title, string Summary, string Markdown) ScreenReport(ScreenResult result, string strategyName)
    {
        var md = new StringBuilder();
        md.AppendLine($"# 选股报告 · {strategyName}");
        md.AppendLine();
        md.AppendLine($"> 数据来源：{(result.Source == "demo" ? "内置演示数据" : "Python 实时行情")} · 生成时间 {result.GeneratedAt:yyyy-MM-dd HH:mm} · 扫描 {result.Scanned} 只，命中 {result.Matched} 只");
        md.AppendLine();

        md.AppendLine("## 筛选条件");
        md.AppendLine();
        if (result.Conditions.Count == 0)
            md.AppendLine("- 全市场扫描");
        foreach (var condition in result.Conditions)
            md.AppendLine($"- {condition}");
        md.AppendLine();

        md.AppendLine("## 命中个股");
        md.AppendLine();
        md.AppendLine(StockTable(result.Rows, includeSignals: true));
        md.AppendLine();

        if (result.Rows.Count > 0)
        {
            var bySector = result.Rows
                .GroupBy(r => r.Sector)
                .OrderByDescending(g => g.Count())
                .Take(6)
                .ToList();
            md.AppendLine("## 行业分布");
            md.AppendLine();
            md.AppendLine("| 行业 | 数量 | 平均涨跌 |");
            md.AppendLine("|---|---:|---:|");
            foreach (var group in bySector)
                md.AppendLine($"| {group.Key} | {group.Count()} | {Signed(group.Average(s => s.ChangePercent))}% |");
            md.AppendLine();

            md.AppendLine("## 重点观察");
            md.AppendLine();
            foreach (var stock in result.Rows.Take(5))
            {
                md.AppendLine($"- **{stock.Name}（{stock.Code}）**：{stock.Price:N2} 元，{Signed(stock.ChangePercent)}%，" +
                              $"换手 {stock.TurnoverRate:0.00}%，PE {stock.Pe:0.0}，RSI {stock.Rsi14:0.0}，信号 {string.Join("/", stock.Signals)}。");
            }

            md.AppendLine();
        }

        md.AppendLine("## 风险提示");
        md.AppendLine();
        md.AppendLine("- 命中结果是按规则排序的候选池，不等于买入名单；请结合公告、财报与仓位管理复核。");
        md.AppendLine("- 演示数据仅用于验证流程；接入实时行情后请确认数据更新时间与复权口径。");
        md.AppendLine("- 本报告由规则引擎生成，不构成投资建议。");
        md.AppendLine();

        var title = $"选股报告 · {strategyName} · {result.GeneratedAt:MM-dd HH:mm}";
        var summary = $"{strategyName}：命中 {result.Matched} 只";
        return (title, summary, md.ToString());
    }

    public static (string Title, string Summary, string Markdown) SectorReport(SectorChain chain)
    {
        var md = new StringBuilder();
        md.AppendLine($"# 产业链报告 · {chain.Name}");
        md.AppendLine();
        md.AppendLine($"> 数据来源：{(chain.Source == "demo" ? "内置演示数据" : "Python 实时行情")} · 生成时间 {DateTime.Now:yyyy-MM-dd HH:mm}");
        md.AppendLine();
        md.AppendLine(chain.Summary);
        md.AppendLine();

        md.AppendLine("## 上下游结构");
        md.AppendLine();
        foreach (var tier in chain.Tiers)
        {
            md.AppendLine($"### {tier.Title}");
            md.AppendLine();
            md.AppendLine($"{tier.Description}：{string.Join("、", tier.Sectors)}。");
            md.AppendLine();
        }

        md.AppendLine("## 成分股表现");
        md.AppendLine();
        md.AppendLine(StockTable(chain.Stocks));
        md.AppendLine();

        md.AppendLine("## 观察要点");
        md.AppendLine();
        md.AppendLine("- 上游看价格与产能，中游看订单与毛利，下游看需求与库存周期；三段同时改善时，产业链才容易走出趋势。");
        md.AppendLine("- 关注各环节的涨价、扩产、资本开支与库存拐点，它们通常先于股价反映在数据里。");
        md.AppendLine("- 本报告由规则引擎生成，不构成投资建议。");
        md.AppendLine();

        var title = $"产业链报告 · {chain.Name} · {DateTime.Now:MM-dd}";
        var summary = $"{chain.Name}：{chain.Tiers.Count} 个环节，{chain.Stocks.Count} 只成分股";
        return (title, summary, md.ToString());
    }

    private static string StockTable(IReadOnlyList<StockQuote> rows, bool includeSignals = false)
    {
        if (rows.Count == 0)
            return "_没有命中的标的。_";

        var md = new StringBuilder();
        md.AppendLine(includeSignals
            ? "| 代码 | 名称 | 行业 | 价格 | 涨跌幅 | 换手率 | PE | RSI | 信号 |"
            : "| 代码 | 名称 | 行业 | 价格 | 涨跌幅 | 换手率 | PE | RSI |");
        md.AppendLine(includeSignals ? "|---|---|---|---:|---:|---:|---:|---:|---|" : "|---|---|---|---:|---:|---:|---:|---:|");
        foreach (var stock in rows)
        {
            var line = $"| {stock.Code} | {stock.Name} | {stock.Sector} | {stock.Price:N2} | {Signed(stock.ChangePercent)}% | {stock.TurnoverRate:0.00}% | {stock.Pe:0.0} | {stock.Rsi14:0.0} |";
            md.AppendLine(includeSignals ? line + $" {string.Join("/", stock.Signals)} |" : line);
        }

        return md.ToString();
    }

    private static string Signed(double value) => value switch
    {
        > 0 => "+" + value.ToString("0.00", Cn),
        < 0 => value.ToString("0.00", Cn),
        _ => "0.00"
    };
}
