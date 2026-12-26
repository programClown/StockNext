using System.Globalization;
using System.Text;
using StockNext.Data.Models;

namespace StockNext.Data.Services;

/// <summary>把行情 / 选股 / 板块结果渲染成一份可保存、可导出的 Markdown 报告。</summary>
public static class ReportBuilder
{
    private static readonly CultureInfo Cn = CultureInfo.GetCultureInfo("zh-CN");

    private static string SourceLabel(string? source) => source switch
    {
        "tushare" => "Tushare 日线 + 腾讯实时行情",
        "sina" => "新浪实时行情",
        "cache" => "上次缓存的本地行情",
        "unavailable" => "实时数据不可用",
        _ => "Python 实时行情"
    };

    public static (string Title, string Summary, string Markdown) MarketReport(MarketSnapshot snapshot)
    {
        var md = new StringBuilder();
        md.AppendLine($"# 市场复盘 · {snapshot.AsOf:yyyy-MM-dd HH:mm}");
        md.AppendLine();
        md.AppendLine($"> 数据来源：{SourceLabel(snapshot.Source)} · 生成时间 {snapshot.AsOf:yyyy-MM-dd HH:mm}" +
                      (string.IsNullOrWhiteSpace(snapshot.Note) ? string.Empty : $" · {snapshot.Note}"));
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
        md.AppendLine($"> 数据来源：{SourceLabel(result.Source)} · 生成时间 {result.GeneratedAt:yyyy-MM-dd HH:mm} · 扫描 {result.Scanned} 只，命中 {result.Matched} 只");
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
        md.AppendLine("- 结果基于实时行情筛选；交易前请确认数据更新时间与复权口径。");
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
        md.AppendLine($"> 数据来源：{SourceLabel(chain.Source)} · 生成时间 {DateTime.Now:yyyy-MM-dd HH:mm}");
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

    // ================================================================== 财报研读报告

    public static (string Title, string Summary, string Markdown) FilingReport(FilingAnalysis a)
    {
        var md = new StringBuilder();
        var m = a.Metrics;
        md.AppendLine($"# 财报研读 · {a.StockName} {(string.IsNullOrEmpty(a.Period) ? a.ReportTitle : a.Period)}");
        md.AppendLine();
        md.AppendLine($"> 依据《手把手教你读财报》的框架提取与排除法检查 · 生成时间 {a.AnalyzedAt:yyyy-MM-dd HH:mm} · 数据来源：{(a.Source.Source == "cninfo" ? "巨潮资讯网" : "本地 PDF")} · PDF 共 {a.PageCount} 页");
        md.AppendLine();
        md.AppendLine($"## 初筛结论：{a.Verdict}（{a.Score} 分）");
        md.AppendLine();
        md.AppendLine(a.VerdictReason);
        md.AppendLine();
        md.AppendLine($"> 重要说明：财报是用来排除企业的。本结论只做规则化的初筛，不是买入评级，也不构成投资建议。");
        md.AppendLine();

        md.AppendLine("## 公司、审计与重要提示");
        md.AppendLine();
        md.AppendLine("| 项目 | 提取结果 |");
        md.AppendLine("|---|---|");
        md.AppendLine($"| 公司 / 简称 / 代码 | {Dash(a.CompanyName)} / {Dash(a.StockName)} / {Dash(a.StockCode)} |");
        md.AppendLine($"| 报告期 | {Dash(a.Period)}（{Dash(a.ReportType)}） |");
        md.AppendLine($"| 审计意见 | {Dash(a.AuditOpinion)} |");
        md.AppendLine($"| 会计师事务所 | {Dash(a.Auditor)} |");
        md.AppendLine($"| 审计报告日期 | {Dash(a.AuditDate)} |");
        md.AppendLine($"| 资金占用 / 违规担保 / 董事无法保证 | {Dash(a.ImportantFlags.FundOccupation)} / {Dash(a.ImportantFlags.IrregularGuarantee)} / {Dash(a.ImportantFlags.DirectorsCannotGuarantee)} |");
        md.AppendLine();

        md.AppendLine("## 核心数字");
        md.AppendLine();
        md.AppendLine("| 指标 | 本期 | 上期 | 同比 |");
        md.AppendLine("|---|---:|---:|---:|");
        md.AppendLine($"| 营业收入（亿元） | {Yi(m.Revenue)} | {Yi(m.RevenuePrior)} | {PctChg(m.Revenue, m.RevenuePrior)} |");
        md.AppendLine($"| 归母净利润（亿元） | {Yi(m.AttributableNetProfit)} | {Yi(m.AttributableNetProfitPrior)} | {PctChg(m.AttributableNetProfit, m.AttributableNetProfitPrior)} |");
        md.AppendLine($"| 扣非归母净利润（亿元） | {Yi(m.DeductedNetProfit)} | {Yi(m.DeductedNetProfitPrior)} | {PctChg(m.DeductedNetProfit, m.DeductedNetProfitPrior)} |");
        md.AppendLine($"| 经营活动现金流净额（亿元） | {Yi(m.NetOperatingCashFlow)} | {Yi(m.NetOperatingCashFlowPrior)} | {PctChg(m.NetOperatingCashFlow, m.NetOperatingCashFlowPrior)} |");
        md.AppendLine($"| 总资产（亿元） | {Yi(m.TotalAssets)} | {Yi(m.TotalAssetsPrior)} | {PctChg(m.TotalAssets, m.TotalAssetsPrior)} |");
        md.AppendLine($"| 归母净资产（亿元） | {Yi(m.ParentEquity)} | {Yi(m.ParentEquityPrior)} | {PctChg(m.ParentEquity, m.ParentEquityPrior)} |");
        md.AppendLine($"| 货币资金（亿元） | {Yi(m.MonetaryFunds)} | {Yi(m.MonetaryFundsPrior)} | {PctChg(m.MonetaryFunds, m.MonetaryFundsPrior)} |");
        md.AppendLine($"| 存货（亿元） | {Yi(m.Inventory)} | {Yi(m.InventoryPrior)} | {PctChg(m.Inventory, m.InventoryPrior)} |");
        md.AppendLine($"| 基本每股收益（元） | {(m.BasicEps is null ? "—" : m.BasicEps.Value.ToString("0.00", Cn))} | {(m.BasicEpsPrior is null ? "—" : m.BasicEpsPrior.Value.ToString("0.00", Cn))} | — |");
        md.AppendLine();

        md.AppendLine("## 排除法与警示项");
        md.AppendLine();
        var checks = a.Checks.Where(c => c.Status == "exclude").Concat(a.Checks.Where(c => c.Status == "warn"))
            .Concat(a.Checks.Where(c => c.Status == "good")).Concat(a.Checks.Where(c => c.Status == "info")).ToList();
        if (checks.Count == 0)
            md.AppendLine("_没有识别到可判断的科目。_");
        foreach (var check in checks)
        {
            md.AppendLine($"### [{StatusLabel(check.Status)}] {check.Title}（{check.Category}）");
            md.AppendLine();
            md.AppendLine(check.Detail);
            if (!string.IsNullOrWhiteSpace(check.BookRef))
                md.AppendLine();
            if (!string.IsNullOrWhiteSpace(check.BookRef))
                md.AppendLine($"> 书中依据：{check.BookRef}");
            md.AppendLine();
        }

        if (a.Portrait is not null)
        {
            md.AppendLine("## 现金流肖像");
            md.AppendLine();
            md.AppendLine($"**{a.Portrait.Code} · {a.Portrait.Name}**：{a.Portrait.Description}{a.Portrait.Assessment}");
            md.AppendLine();
        }

        md.AppendLine("## 优质企业 5 组数据（第四章第三节）");
        md.AppendLine();
        foreach (var item in a.QualityConditions)
            md.AppendLine($"- [{StatusLabel(item.Status)}] **{item.Title}**：{item.Detail}");
        md.AppendLine();

        md.AppendLine("## 财务指标");
        md.AppendLine();
        md.AppendLine("| 分组 | 指标 | 数值 | 公式 | 解读 |");
        md.AppendLine("|---|---|---:|---|---|");
        foreach (var r in a.Ratios)
            md.AppendLine($"| {r.Group} | {r.Name} | {r.Value} | {r.Formula} | {r.Assessment} |");
        md.AppendLine();

        if (a.ManagementNotes.Count > 0)
        {
            md.AppendLine("## 董事会报告与重要事项要点");
            md.AppendLine();
            foreach (var note in a.ManagementNotes)
                md.AppendLine($"- **{note.Title}**：{note.Text}");
            md.AppendLine();
        }

        foreach (var statement in a.Statements)
        {
            md.AppendLine($"## {statement.Name}（第 {statement.StartPage}–{statement.EndPage} 页，原表单位：{statement.Unit}）");
            md.AppendLine();
            md.AppendLine("| 项目 | 本期（亿元） | 上期（亿元） |");
            md.AppendLine("|---|---:|---:|");
            foreach (var item in statement.Items)
                md.AppendLine($"| {item.Label.Replace("|", "/")} | {YiRaw(item.Current)} | {YiRaw(item.Prior)} |");
            md.AppendLine();
        }

        md.AppendLine("## 使用说明");
        md.AppendLine();
        md.AppendLine("- 提取只做文本规则识别；数字以“元”统一换算后按亿元展示，个别版式差异可能漏项，关键结论请对照 PDF 原表。");
        md.AppendLine("- 每条判断后的“书中依据”对应《手把手教你读财报》相应章节的方法；本报告不构成投资建议。");
        md.AppendLine();

        var title = $"财报研读 · {a.StockName} {a.Period}".Trim();
        return (title, a.Summary, md.ToString());
    }

    // ================================================================== 财报 N 年环比报告

    public static (string Title, string Summary, string Markdown) FilingYoyReport(FilingYoyAnalysis a)
    {
        var md = new StringBuilder();
        md.AppendLine($"# 财报近 {a.Years} 年环比 · {a.Name}（{a.Code}）");
        md.AppendLine();
        md.AppendLine($"> 数据来源：{a.SourceLabel} · 展示区间 {a.StartPeriod} ～ {a.EndPeriod}（{a.Rows.Count} 个年度）· 生成时间 {a.GeneratedAt:yyyy-MM-dd HH:mm}");
        md.AppendLine();
        md.AppendLine($"## 规则判断：{a.Verdict}");
        md.AppendLine();
        md.AppendLine(a.Summary);
        md.AppendLine();
        md.AppendLine("## 规模与现金流逐年环比");
        md.AppendLine();
        md.AppendLine("| 年度 | 营业总收入（亿） | 营收环比 | 归母净利润（亿） | 净利环比 | 扣非净利润（亿） | 扣非环比 | 经营现金流（亿） | 现金流环比 | 总资产（亿） | 总资产环比 | 归母净资产（亿） | 净资产环比 |");
        md.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var r in a.Rows)
            md.AppendLine($"| {r.Year} | {Yi(r.TotalRevenue)} | {SignedPct(r.RevenueYoyPct)} | {Yi(r.AttributableNetProfit)} | {SignedPct(r.NetProfitYoyPct)} | {Yi(r.DeductedNetProfit)} | {SignedPct(r.DeductedNetProfitYoyPct)} | {Yi(r.OperatingCashFlow)} | {SignedPct(r.OperatingCashFlowYoyPct)} | {Yi(r.TotalAssets)} | {SignedPct(r.TotalAssetsYoyPct)} | {Yi(r.ParentEquity)} | {SignedPct(r.ParentEquityYoyPct)} |");
        md.AppendLine();
        md.AppendLine("## 盈利质量与结构");
        md.AppendLine();
        md.AppendLine("| 年度 | 货币资金（亿） | 货币资金环比 | 存货（亿） | 存货环比 | 毛利率 | 毛利率变动（百分点） | 净利率 | ROE | 资产负债率 | 经营现金流/净利润 | 每股收益（元） |");
        md.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var r in a.Rows)
            md.AppendLine($"| {r.Year} | {Yi(r.MonetaryFunds)} | {SignedPct(r.MonetaryFundsYoyPct)} | {Yi(r.Inventory)} | {SignedPct(r.InventoryYoyPct)} | {PctOne(r.GrossMarginPct)} | {SignedPoints(r.GrossMarginChange)} | {PctOne(r.NetMarginPct)} | {PctOne(r.RoePct)} | {PctOne(r.DebtRatioPct)} | {Num2(r.CashQuality)} | {Num2(r.BasicEps)} |");
        md.AppendLine();
        md.AppendLine("## N 年累计与年复合增长率");
        md.AppendLine();
        md.AppendLine("| 指标 | 区间累计 | 年复合（CAGR） |");
        md.AppendLine("|---|---:|---:|");
        md.AppendLine($"| 营业总收入 | {SignedPct(a.RevenuePeriodChangePct)} | {SignedPct(a.RevenueCagrPct)} |");
        md.AppendLine($"| 归母净利润 | {SignedPct(a.NetProfitPeriodChangePct)} | {SignedPct(a.NetProfitCagrPct)} |");
        md.AppendLine($"| 经营现金流净额 | {SignedPct(a.OperatingCashFlowPeriodChangePct)} | {SignedPct(a.OperatingCashFlowCagrPct)} |");
        md.AppendLine();
        md.AppendLine("## 数据与口径说明");
        md.AppendLine();
        md.AppendLine($"- 数据来源：{a.SourceLabel}；取最近 {a.Years + 1} 个年度（12-31 报告期）计算，多取一年用于计算最早展示年度的环比。");
        md.AppendLine("- 环比 = 本年较上年的变化率（年度口径下与同比一致；上年为负时按绝对值计算）；N 年累计与年复合增长率按展示区间首尾年度计算。");
        md.AppendLine("- 本功能数值为公开年度财报的通用口径（合并报表），与本地 PDF 按《手把手教你读财报》提取的数字可能存在细微差异，请以年报原表为准。");
        if (!string.IsNullOrWhiteSpace(a.Note))
            md.AppendLine($"- 数据源备注：{a.Note}");
        md.AppendLine("- 规则判断只根据营收与归母净利润的环比 / 年复合方向划分，不构成买入或卖出评级，也不预测未来。");
        md.AppendLine();

        var title = $"财报近 {a.Years} 年环比 · {a.Name}（{a.Code}）";
        var summary = $"{a.Name}（{a.Code}）近 {a.Years} 年：营收年复合 {SignedPct(a.RevenueCagrPct)}，归母净利润年复合 {SignedPct(a.NetProfitCagrPct)} · {a.Verdict}";
        return (title, summary, md.ToString());
    }

    private static string SignedPct(double? value) => value is null
        ? "—"
        : value.Value.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + "%";

    private static string SignedPoints(double? value) => value is null
        ? "—"
        : value.Value.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);

    private static string PctOne(double? value) => value is null
        ? "—"
        : value.Value.ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static string Num2(double? value) => value is null
        ? "—"
        : value.Value.ToString("0.00", CultureInfo.InvariantCulture);

    // ================================================================== 个股档案报告

    public static (string Title, string Summary, string Markdown) ProfileReport(ProfileAnalysis a)
    {
        var md = new StringBuilder();
        var o = a.Options;
        md.AppendLine($"# 个股档案 · {a.Name}（{a.Code}）");
        md.AppendLine();
        md.AppendLine($"> 数据来源：{SourceLabel(a.Source)}（{a.Source}，{a.Adjust}）· 日线区间 {a.FirstDate} ～ {a.LastDate}（{a.BarCount} 根）· 生成时间 {a.AsOf:yyyy-MM-dd HH:mm}");
        md.AppendLine();
        md.AppendLine($"## 结论：{a.Verdict}");
        md.AppendLine();
        md.AppendLine(a.Summary);
        md.AppendLine();
        md.AppendLine("> 说明：形态统计只描述历史事实与规则筛选，不预测未来，也不构成投资建议。");
        md.AppendLine();

        md.AppendLine("## F10 简况");
        md.AppendLine();
        md.AppendLine("| 项目 | 内容 |");
        md.AppendLine("|---|---|");
        foreach (var fact in a.Facts)
            md.AppendLine($"| {Cell(fact.Label)} | {Cell(fact.Value)} |");
        md.AppendLine();

        md.AppendLine("## 历史高低点与当前位置");
        md.AppendLine();
        md.AppendLine("| 极值 | 价格（元） | 日期 | 最新价相对该点 |");
        md.AppendLine("|---|---:|---|---:|");
        foreach (var e in new[] { a.LowestClose, a.LowestLow, a.HighestClose, a.HighestHigh })
            md.AppendLine($"| {e.Label} | {e.Price:N2} | {e.Date} | {Signed(e.FromNowPct)}% |");
        md.AppendLine();
        md.AppendLine($"- 当前历史分位：**{a.HistoricPercentile:0.0}%**（最新收盘在全部历史收盘中的位置）；区间位置：**{a.RangePosition:0.0}%**（0% = 历史最低，100% = 历史最高）。");
        md.AppendLine();

        var windowLabel = a.YearLows.Count > 0 ? string.Join(" / ", a.YearLows.Select(y => y.Years)) : o.NearYears.ToString(CultureInfo.InvariantCulture);
        md.AppendLine($"## 近 n 年股价低位（近 {windowLabel} 年）");
        md.AppendLine();
        if (a.YearLows.Count == 0)
        {
            md.AppendLine("_数据不足，无法计算近 n 年低位。_");
        }
        else
        {
            md.AppendLine("| 区间 | 起始日 | 最低收盘 | 最低日 | 盘中最低 | 最高收盘 | 当前区间分位 | 距最低 | 距最高 | 是否低位 |");
            md.AppendLine("|---|---|---:|---|---:|---:|---:|---:|---:|---|");
            foreach (var y in a.YearLows)
                md.AppendLine($"| {y.Label}（{y.Bars} 根） | {y.StartDate} | {y.LowClose:N2} | {y.LowCloseDate} | {y.LowPrice:N2} | {y.HighClose:N2} | {y.CurrentPercentile:0.0}% | {Signed(y.FromLowPct)}% | {Signed(y.FromHighPct)}% | {(y.InLowZone ? "是（≤ 20%）" : "—")} |");
            md.AppendLine();
            md.AppendLine("> 区间按自然年回看（起点取不早于最新交易日 − n 年的第一根日 K）；当前区间分位 = 最新收盘在该区间全部收盘中的分位；距最低 / 距最高为最新收盘相对区间最低 / 最高收盘的涨跌幅。");
        }

        md.AppendLine();
        md.AppendLine("## 区间表现与波动");
        md.AppendLine();
        md.AppendLine("| 指标 | 数值 | 备注 |");
        md.AppendLine("|---|---|---|");
        foreach (var stat in a.Stats)
            md.AppendLine($"| {Cell(stat.Label)} | {Cell(stat.Value)} | {Cell(stat.Note)} |");
        md.AppendLine();

        md.AppendLine($"## 连续上涨 / 连续下跌（≥ {o.StreakMinDays} 天，按收盘价逐日比较）");
        md.AppendLine();
        if (a.Streaks.Count == 0)
        {
            md.AppendLine($"_没有连续 {o.StreakMinDays} 天以上的上涨或下跌区间。_");
        }
        else
        {
            md.AppendLine("| 方向 | 天数 | 起始日 | 结束日 | 起点价 | 终点价 | 区间涨跌 | 延续至今 |");
            md.AppendLine("|---|---:|---|---|---:|---:|---:|---|");
            foreach (var s in a.Streaks.Take(30))
                md.AppendLine($"| {(s.Kind == "up" ? "连涨" : "连跌")} | {s.Days} | {s.StartDate} | {s.EndDate} | {s.StartPrice:N2} | {s.EndPrice:N2} | {Signed(s.ChangePct)}% | {(s.IsCurrent ? "是" : "—")} |");
            md.AppendLine();
            md.AppendLine($"> 共 {a.Streaks.Count} 段满足条件，上表按天数从长到短列出前 {Math.Min(30, a.Streaks.Count)} 段。");
        }

        md.AppendLine();
        md.AppendLine($"## 横盘区间（收盘价振幅 ≤ {o.FlatAmplitudePct:0.##}%，持续 ≥ {o.FlatMinDays} 天）");
        md.AppendLine();
        if (a.FlatRanges.Count == 0)
        {
            md.AppendLine("_没有满足条件的横盘区间。_");
        }
        else
        {
            md.AppendLine("| 起始日 | 结束日 | 天数 | 最低收盘 | 最高收盘 | 中枢 | 振幅 | 日均成交量 | 延续至今 |");
            md.AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---|");
            foreach (var f in a.FlatRanges.Take(20))
                md.AppendLine($"| {f.StartDate} | {f.EndDate} | {f.Days} | {f.Low:N2} | {f.High:N2} | {f.Center:N2} | {f.AmplitudePct:0.0}% | {f.AvgVolume:N0} | {(f.IsCurrent ? "是" : "—")} |");
            md.AppendLine();
            md.AppendLine($"> 共 {a.FlatRanges.Count} 段（互不重叠，按天数从长到短）；当前已连续横盘 {a.CurrentFlatDays} 天。");
        }

        md.AppendLine();
        md.AppendLine($"## 低位横盘（≥ {o.LowBaseMinMonths} 个月，振幅 ≤ {o.LowBaseAmplitudePct:0.##}%，区间均价分位 ≤ {o.LowBaseMaxPercentile:0}%）");
        md.AppendLine();
        if (a.LowBases.Count == 0)
        {
            md.AppendLine("_没有发现满足条件的低位横盘区间，可放宽月数或振幅阈值后重新分析。_");
        }
        else
        {
            md.AppendLine("| 起始日 | 结束日 | 月数 | 交易日 | 区间最低 | 区间最高 | 均价 | 振幅 | 均价分位 | 延续至今 |");
            md.AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---:|---|");
            foreach (var b in a.LowBases)
                md.AppendLine($"| {b.StartDate} | {b.EndDate} | {b.Months:0.0} | {b.Days} | {b.Low:N2} | {b.High:N2} | {b.AvgPrice:N2} | {b.AmplitudePct:0.0}% | {b.Percentile:0.0}% | {(b.IsCurrent ? "是" : "—")} |");
        }

        md.AppendLine();
        md.AppendLine("## 成交密集区（关键价位）");
        md.AppendLine();
        if (a.Levels.Count == 0)
        {
            md.AppendLine("_数据不足，未计算成交密集区。_");
        }
        else
        {
            md.AppendLine("| 价格区间（元） | 中枢 | 成交量占比 | 最新价相对中枢 | 角色 |");
            md.AppendLine("|---|---:|---:|---:|---|");
            foreach (var level in a.Levels)
                md.AppendLine($"| {level.PriceRange} | {level.Center:N2} | {level.VolumeSharePct:0.0}% | {Signed(level.DistancePct)}% | {level.Role} |");
        }

        md.AppendLine();
        md.AppendLine("## 计算口径");
        md.AppendLine();
        md.AppendLine("- 全部基于前复权日线；连续上涨 / 下跌按收盘价逐日比较（收盘价高于前一日记上涨，低于记下跌，持平中断）。");
        md.AppendLine("- 横盘区间：连续交易日内收盘价最高与最低之差 ÷ 最低收盘 ≤ 阈值；按天数从长到短列出互不重叠的区间。");
        md.AppendLine("- 低位横盘：区间持续 ≥ 设定月数（按每月 20.44 个交易日折算）、振幅 ≤ 阈值，且区间均价在全部历史收盘中的分位 ≤ 设定上限。");
        md.AppendLine("- 历史分位：全部历史收盘中 ≤ 最新收盘的样本占比；区间位置按盘中最低–最高线性折算。");
        md.AppendLine("- 近 n 年股价低位：按自然年回看（最新交易日 − n 年），给出区间最低 / 最高收盘与盘中最低、当前区间分位、距最低 / 距最高；区间分位 ≤ 20% 记为「低位」。");
        md.AppendLine("- 成交密集区：用典型价（高 + 低 + 收）÷ 3 把成交量分到 24 个价格档，取成交量最大的 3 个不相邻档位。");
        md.AppendLine("- 年化波动率：日收益率样本标准差 × √250；历史最大回撤按收盘价的运行最高点回撤计算。");
        md.AppendLine("- 本报告由规则引擎生成，不构成投资建议；F10 简况以数据源为准，交易前请复核公告与财报。");
        md.AppendLine();

        var title = $"个股档案 · {a.Name}（{a.Code}）· {a.AsOf:MM-dd HH:mm}";
        var lowBaseText = a.LowBases.Count > 0 ? $"最长低位横盘 {a.LowBases[0].Months:0.0} 个月" : "无低位横盘";
        var summary = $"{a.Name}（{a.Code}）{a.Verdict} · 历史分位 {a.HistoricPercentile:0.0}% · 最低 {a.LowestClose.Price:N2} / 最高 {a.HighestClose.Price:N2} · {lowBaseText}";
        return (title, summary, md.ToString());
    }

    private static string Cell(string text) => string.IsNullOrWhiteSpace(text) ? "—" : text.Replace("|", "/").Replace("\r", " ").Replace("\n", " ");

    // ================================================================== 海龟交易法则报告

    public static (string Title, string Summary, string Markdown) TurtleReport(TurtleAnalysis a)
    {
        var md = new StringBuilder();
        md.AppendLine($"# 海龟交易法则分析 · {a.Name}（{a.Code}）");
        md.AppendLine();
        md.AppendLine($"> 规则来源：《海龟交易法则》（柯蒂斯·费思）原版海龟交易法则与第十章海龟式交易系统 · 生成时间 {a.AsOf:yyyy-MM-dd HH:mm} · 数据来源：{SourceLabel(a.Source)}（{a.Source}，{a.Adjust}）");
        md.AppendLine();
        md.AppendLine($"## 结论：{a.Verdict}");
        md.AppendLine();
        md.AppendLine(a.Summary);
        md.AppendLine();
        md.AppendLine("> 机械交易系统只给出概率与纪律，不预测未来；A 股无法做空，原文中的空头信号仅作趋势与风险参考。本报告不构成投资建议。");
        md.AppendLine();

        md.AppendLine("## N 与头寸单位（头寸规模）");
        md.AppendLine();
        md.AppendLine("| 项目 | 数值 |");
        md.AppendLine("|---|---:|");
        md.AppendLine($"| 最新收盘 / 涨跌 | {a.LastClose:N2}（{Signed(a.LastChangePct)}%） |");
        md.AppendLine($"| 数据区间 | {a.FirstDate} ～ {a.LastDate}（{a.BarCount} 根日 K） |");
        md.AppendLine($"| N = ATR(20) | {a.N:N2}（占股价 {a.NPercent:0.00}%） |");
        md.AppendLine($"| 绝对波动幅度（1N × 每股） | {a.DollarVolatility:N2} 元 |");
        md.AppendLine($"| 账户规模 | {a.Capital:N0} 元 |");
        md.AppendLine($"| 1 个单位风险（账户 1%） | {a.UnitRisk:N0} 元 |");
        md.AppendLine($"| 每单位股数（向下取整到 100 股） | {a.SharesPerUnitText} |");
        md.AppendLine($"| 每单位市值 | {a.PositionValuePerUnit:N0} 元 |");
        md.AppendLine($"| 市场状态（第二章） | {a.MarketState} · {a.MarketStateDetail} |");
        md.AppendLine();

        md.AppendLine("## 系统 1 / 系统 2 当前状态（历史回放至最新交易日）");
        md.AppendLine();
        foreach (var s in new[] { a.System1, a.System2 })
        {
            md.AppendLine($"### {s.Name}");
            md.AppendLine();
            md.AppendLine($"- 入市：{s.EntryRule}");
            md.AppendLine($"- 退出：{s.ExitRule}");
            md.AppendLine($"- 当前状态：**{s.Status}** · {s.SignalText}");
            md.AppendLine($"- 向上突破触发价：{s.EntryUpper:N2}；向下突破参考价：{s.EntryLower:N2}；多头退出/跌破参考线：{s.ExitLower:N2}；止损参考：{s.CurrentStop:N2}");
            if (!s.InPosition)
                md.AppendLine($"- 上次突破：{(s.LastBreakoutWasWinner ? "盈利性突破（系统1 需等 55 日保障性突破）" : "亏损性突破或尚未突破（20 日突破有效）")}");
            if (!string.IsNullOrWhiteSpace(s.PositionNote))
                md.AppendLine($"- 持仓说明：{s.PositionNote}");
            md.AppendLine();
        }

        if (a.Plan.Count > 0)
        {
            md.AppendLine($"## 分批建仓计划（按 {a.PlanSystemName}）");
            md.AppendLine();
            md.AppendLine($"以 {a.PlanBasePrice:N2} 为第 1 个单位触发价，每隔 0.5N 加仓，最多 4 个单位；加仓后全部头寸止损上移至最新单位 − 2N。");
            md.AppendLine();
            md.AppendLine("| 单位 | 触发价 | 加仓后统一止损 | 每单位股数 | 市值 | 其余单位风险 |");
            md.AppendLine("|---:|---:|---:|---:|---:|---:|");
            foreach (var p in a.Plan)
                md.AppendLine($"| 第 {p.Unit} 单位 | {p.TriggerText} | {p.StopText} | {p.SharesText} | {p.ValueText} | {p.RiskText} |");
            md.AppendLine();
        }

        md.AppendLine("## 第十章六个海龟式系统当前读数");
        md.AppendLine();
        md.AppendLine("| 系统 | 规则 | 当前信号 | 读数 |");
        md.AppendLine("|---|---|---|---|");
        foreach (var s in a.SixSystems)
            md.AppendLine($"| {s.Name} | {s.Rule} | {s.Signal} | {s.Detail} |");
        md.AppendLine();

        md.AppendLine("## 历史回测（只做多，规则见下）");
        md.AppendLine();
        md.AppendLine("| 指标 | 系统1（20日突破 / 10日退出） | 系统2（55日突破 / 20日退出） |");
        md.AppendLine("|---|---:|---:|");
        md.AppendLine($"| 交易次数 / 胜率 | {a.BacktestSystem1.Trades} / {a.BacktestSystem1.WinRate:0.0}% | {a.BacktestSystem2.Trades} / {a.BacktestSystem2.WinRate:0.0}% |");
        md.AppendLine($"| 平均盈利 R / 平均亏损 R | {a.BacktestSystem1.AvgWinR:0.00} / {a.BacktestSystem1.AvgLossR:0.00} | {a.BacktestSystem2.AvgWinR:0.00} / {a.BacktestSystem2.AvgLossR:0.00} |");
        md.AppendLine($"| 期望值 R / 盈亏比 | {a.BacktestSystem1.ExpectancyR:0.00} / {a.BacktestSystem1.PayoffRatio:0.00} | {a.BacktestSystem2.ExpectancyR:0.00} / {a.BacktestSystem2.PayoffRatio:0.00} |");
        md.AppendLine($"| 累计收益 / 年化 CAGR | {a.BacktestSystem1.TotalReturnPct:0.0}% / {a.BacktestSystem1.CagrPct:0.0}% | {a.BacktestSystem2.TotalReturnPct:0.0}% / {a.BacktestSystem2.CagrPct:0.0}% |");
        md.AppendLine($"| 最大衰落 / MAR 比率 | {a.BacktestSystem1.MaxDrawdownPct:0.0}% / {a.BacktestSystem1.MarRatio:0.00} | {a.BacktestSystem2.MaxDrawdownPct:0.0}% / {a.BacktestSystem2.MarRatio:0.00} |");
        md.AppendLine();
        md.AppendLine($"> 回测口径：{a.BacktestSystem1.Assumptions}");
        md.AppendLine();

        if (a.BacktestSystem2.RecentTrades.Count > 0)
        {
            md.AppendLine("### 系统2 最近交易");
            md.AppendLine();
            md.AppendLine("| # | 入市日 | 退出日 | 入市价 | 退出价 | N | 单位 | 盈亏% | R | 原因 | 持有天数 |");
            md.AppendLine("|---:|---|---|---:|---:|---:|---:|---:|---:|---|---:|");
            foreach (var t in a.BacktestSystem2.RecentTrades)
                md.AppendLine($"| {t.No} | {t.EntryDate} | {t.ExitDate} | {t.EntryPrice:N2} | {t.ExitPrice:N2} | {t.EntryN:N2} | {t.Units} | {t.PnlPct:+0.00;-0.00;0.00}% | {t.RMultiple:0.00} | {t.ExitReason} | {t.HoldingDays} |");
            md.AppendLine();
        }

        foreach (var s in a.SixSystems)
        {
            md.AppendLine($"### {s.Name}");
            md.AppendLine();
            md.AppendLine($"{s.Rule}");
            md.AppendLine();
            md.AppendLine($"- 当前：{s.Signal} — {s.Detail}");
            md.AppendLine();
        }

        md.AppendLine("## 本工具对海龟法则的实现口径");
        md.AppendLine();
        md.AppendLine("- **N**：真实波动幅度 TR = Max(H−L, H−PDC, PDC−L)，首个 N 取前 20 日 TR 的简单平均，其后按 N =（19 × 前一日 N + 当日 TR）÷ 20 递推（原版法则的 ATR(20)）。");
        md.AppendLine("- **入市**：收盘前价格超越过去 20 日（系统1）或 55 日（系统2）的最高点即买入；回测用日线最高价触及突破价 + 0.01 元视为成交，跳空时按开盘价。");
        md.AppendLine("- **系统1 跳过法则**：上一次突破是盈利性突破（以盈利退出）时跳过当前的 20 日突破，改用 55 日突破作为保障性入市点；上次为亏损性突破（止损或亏损退出）则 20 日突破有效。");
        md.AppendLine("- **加仓**：首单位后每上涨 0.5N 加 1 个单位，最多 4 个单位；加仓后所有单位止损移到最新入市价 − 2N。");
        md.AppendLine("- **止损**：任何一笔交易风险不超过 2%，即入市价 − 2N（跳空按开盘价）。原文另述“双重损失”备选：止损 0.5N，回到原入市价重新建仓。");
        md.AppendLine("- **退出**：系统1 跌破过去 10 日最低点、系统2 跌破过去 20 日最低点，所有单位一起退出。");
        md.AppendLine("- **头寸单位**：每 1N 价格变动 = 账户净值的 1%，所以 1 个单位 = 账户 1% ÷ N 股（A 股按 100 股取整）；上限：单个市场 4 个单位，高度关联市场 6 个，松散关联市场 10 个，单一方向 12 个。");
        md.AppendLine("- **回测**：按账户净值逐日盯市计算权益曲线与最大衰落；每单位风险为建仓时净值的 1%，不计佣金、印花税与滑点；A 股只能做多，空头突破不交易。");
        md.AppendLine("- **市场状态**（第二章）：近 60 个交易日涨跌幅绝对值 ≥ 8% 视为有趋势；年化波动率 ≥ 35%（或 N 占股价 ≥ 2.5%）视为高波动，据此区分稳定平静 / 稳定波动 / 平静的趋势 / 波动的趋势。");
        md.AppendLine();
        md.AppendLine("## 成功海龟的四个原则（第十四章）");
        md.AppendLine();
        md.AppendLine("1. **掌握优势**：找到期望值为正的交易策略；");
        md.AppendLine("2. **管理风险**：控制风险、守住阵地，否则正期望系统也等不到兑现那天；");
        md.AppendLine("3. **坚定不移**：唯有坚定不移地执行，才能获得系统的正期望值；");
        md.AppendLine("4. **简单明了**：长久来看，简单的系统比复杂的系统更有生命力。");
        md.AppendLine();

        var title = $"海龟分析 · {a.Name} {a.AsOf:MM-dd HH:mm}";
        return (title, a.Summary, md.ToString());
    }

    private static string Dash(string value) => string.IsNullOrWhiteSpace(value) ? "未识别" : value;

    private static string Yi(double? value) => value is null ? "—" : (value.Value / 1e8).ToString("0.00", Cn);

    private static string YiRaw(double? value) => value is null ? "—" : (value.Value / 1e8).ToString("0.00", Cn);

    private static string PctChg(double? current, double? prior)
        => current is null || prior is null || prior == 0 ? "—" : Signed((current.Value / prior.Value - 1) * 100) + "%";

    private static string StatusLabel(string status) => status switch
    {
        "exclude" => "排除",
        "warn" => "警示",
        "good" => "正面",
        _ => "信息"
    };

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
