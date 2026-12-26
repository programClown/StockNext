using System.Globalization;
using StockNext.Data.Models;

namespace StockNext.Data.Services;

/// <summary>
/// 财报近 N 年环比：把年度财务序列（Tushare Pro / 新浪财经的 12-31 年报口径）按年度计算环比、
/// 区间累计与年复合增长率，并给出基于营收 / 归母净利润增速的规则判断。
/// 只描述已公开的年度数据，不预测未来，也不构成投资建议。
/// </summary>
public static class FilingYoyAnalyzer
{
    private static readonly CultureInfo Cn = CultureInfo.GetCultureInfo("zh-CN");

    public const int MinYears = 1;
    public const int MaxYears = 10;

    public static int NormalizeYears(int years) => Math.Clamp(years <= 0 ? 5 : years, MinYears, MaxYears);

    public static FilingYoyAnalysis Analyze(FilingYearSeries series, int years, string? fallbackName = null)
    {
        var optYears = NormalizeYears(years);
        var ordered = series.Rows
            .Where(r => !string.IsNullOrWhiteSpace(r.Period))
            .OrderBy(r => r.Period, StringComparer.Ordinal)
            .ToList();
        var code = string.IsNullOrWhiteSpace(series.Code) ? string.Empty : series.Code.Trim();
        var name = !string.IsNullOrWhiteSpace(series.Name)
            ? series.Name
            : !string.IsNullOrWhiteSpace(fallbackName) ? fallbackName : code;

        var analysis = new FilingYoyAnalysis
        {
            Code = code,
            Name = name,
            Years = optYears,
            Source = series.Source,
            SourceLabel = series.Source switch
            {
                "tushare" => "Tushare Pro 年度财报",
                "sina" => "新浪财经年度财务摘要",
                _ => "公开年度财报数据"
            },
            GeneratedAt = DateTime.Now,
            Note = series.Note
        };

        if (ordered.Count == 0)
        {
            analysis.Verdict = "数据不足";
            analysis.VerdictTone = "info";
            analysis.Summary = "没有可用的年度财务数据，无法计算 N 年环比。";
            return analysis;
        }

        var computed = new List<FilingYoyRow>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var cur = ordered[i];
            var prev = i > 0 ? ordered[i - 1] : null;
            computed.Add(new FilingYoyRow
            {
                Year = ParseYear(cur.Period),
                Period = cur.Period,
                TotalRevenue = Round2(cur.TotalRevenue),
                RevenueYoyPct = Yoy(cur.TotalRevenue, prev?.TotalRevenue),
                AttributableNetProfit = Round2(cur.AttributableNetProfit),
                NetProfitYoyPct = Yoy(cur.AttributableNetProfit, prev?.AttributableNetProfit),
                DeductedNetProfit = Round2(cur.DeductedNetProfit),
                DeductedNetProfitYoyPct = Yoy(cur.DeductedNetProfit, prev?.DeductedNetProfit),
                OperatingCashFlow = Round2(cur.OperatingCashFlow),
                OperatingCashFlowYoyPct = Yoy(cur.OperatingCashFlow, prev?.OperatingCashFlow),
                TotalAssets = Round2(cur.TotalAssets),
                TotalAssetsYoyPct = Yoy(cur.TotalAssets, prev?.TotalAssets),
                ParentEquity = Round2(cur.ParentEquity),
                ParentEquityYoyPct = Yoy(cur.ParentEquity, prev?.ParentEquity),
                MonetaryFunds = Round2(cur.MonetaryFunds),
                MonetaryFundsYoyPct = Yoy(cur.MonetaryFunds, prev?.MonetaryFunds),
                Inventory = Round2(cur.Inventory),
                InventoryYoyPct = Yoy(cur.Inventory, prev?.Inventory),
                GrossMarginPct = Round1(cur.GrossMarginPct),
                GrossMarginChange = ChangePoints(cur.GrossMarginPct, prev?.GrossMarginPct),
                NetMarginPct = Round1(cur.NetMarginPct),
                RoePct = Round1(cur.RoePct),
                DebtRatioPct = Round1(cur.DebtRatioPct),
                BasicEps = Round2(cur.BasicEps),
                CashQuality = cur.OperatingCashFlow is not null && cur.NetProfit is > 0
                    ? Math.Round(cur.OperatingCashFlow.Value / cur.NetProfit.Value, 2)
                    : null
            });
        }

        // 只展示最近 N 个年度；升序计算出的环比保留在行里，展示时从新到旧。
        var window = computed.TakeLast(optYears).ToList();
        analysis.Rows = window.AsEnumerable().Reverse().ToList();
        analysis.StartPeriod = window[0].Period;
        analysis.EndPeriod = window[^1].Period;

        var first = window[0];
        var last = window[^1];
        var intervals = window.Count - 1;
        analysis.RevenuePeriodChangePct = PeriodChange(first.TotalRevenue, last.TotalRevenue);
        analysis.NetProfitPeriodChangePct = PeriodChange(first.AttributableNetProfit, last.AttributableNetProfit);
        analysis.OperatingCashFlowPeriodChangePct = PeriodChange(first.OperatingCashFlow, last.OperatingCashFlow);
        analysis.RevenueCagrPct = Cagr(first.TotalRevenue, last.TotalRevenue, intervals);
        analysis.NetProfitCagrPct = Cagr(first.AttributableNetProfit, last.AttributableNetProfit, intervals);
        analysis.OperatingCashFlowCagrPct = Cagr(first.OperatingCashFlow, last.OperatingCashFlow, intervals);

        (analysis.Verdict, analysis.VerdictTone) = Judge(analysis, last);
        analysis.Summary = BuildSummary(analysis, window);
        return analysis;
    }

    private static (string Verdict, string Tone) Judge(FilingYoyAnalysis a, FilingYoyRow latest)
    {
        var revYoy = latest.RevenueYoyPct;
        var profitYoy = latest.NetProfitYoyPct;
        var revCagr = a.RevenueCagrPct;
        var profitCagr = a.NetProfitCagrPct;
        if (revYoy is null && profitYoy is null && revCagr is null && profitCagr is null)
            return ("数据有限", "info");

        if ((revYoy ?? 0) >= 0 && (profitYoy ?? 0) >= 0 && (revCagr ?? 0) >= 0 && (profitCagr ?? 0) >= 0)
            return ("规模扩张", "good");
        if ((revYoy ?? 0) < 0 || (profitYoy ?? 0) < 0 || (revCagr ?? 0) < 0 || (profitCagr ?? 0) < 0)
            return ("增长承压", "warn");
        return ("趋势平稳", "info");
    }

    private static string BuildSummary(FilingYoyAnalysis a, List<FilingYoyRow> window)
    {
        var first = window[0];
        var last = window[^1];
        var parts = new List<string>();
        parts.Add(window.Count > 1
            ? $"{a.Name}（{a.Code}）{first.Year}–{last.Year} 共 {window.Count} 个年度，数据来源：{a.SourceLabel}"
            : $"{a.Name}（{a.Code}）{last.Year} 年度，数据来源：{a.SourceLabel}");

        if (window.Count > 1)
        {
            parts.Add($"营业总收入由 {Yi(first.TotalRevenue)} 变为 {Yi(last.TotalRevenue)}（累计 {SignedPct(a.RevenuePeriodChangePct)}，年复合 {SignedPct(a.RevenueCagrPct)}）");
            parts.Add($"归母净利润由 {Yi(first.AttributableNetProfit)} 变为 {Yi(last.AttributableNetProfit)}（累计 {SignedPct(a.NetProfitPeriodChangePct)}，年复合 {SignedPct(a.NetProfitCagrPct)}）");
            parts.Add($"经营现金流净额由 {Yi(first.OperatingCashFlow)} 变为 {Yi(last.OperatingCashFlow)}（累计 {SignedPct(a.OperatingCashFlowPeriodChangePct)}，年复合 {SignedPct(a.OperatingCashFlowCagrPct)}）");
        }
        else
        {
            parts.Add($"营业总收入 {Yi(last.TotalRevenue)}（环比 {SignedPct(last.RevenueYoyPct)}）");
            parts.Add($"归母净利润 {Yi(last.AttributableNetProfit)}（环比 {SignedPct(last.NetProfitYoyPct)}）");
            parts.Add($"经营现金流净额 {Yi(last.OperatingCashFlow)}（环比 {SignedPct(last.OperatingCashFlowYoyPct)}）");
        }

        parts.Add($"{last.Year} 年环比：营收 {SignedPct(last.RevenueYoyPct)}、归母净利润 {SignedPct(last.NetProfitYoyPct)}、" +
                  $"扣非净利润 {SignedPct(last.DeductedNetProfitYoyPct)}、经营现金流 {SignedPct(last.OperatingCashFlowYoyPct)}");
        if (last.GrossMarginPct is not null || last.RoePct is not null)
        {
            parts.Add($"毛利率 {(last.GrossMarginPct is null ? "—" : $"{last.GrossMarginPct:0.0}%")}" +
                      $"（较上年 {SignedPoints(last.GrossMarginChange)} 个百分点）、" +
                      $"ROE {(last.RoePct is null ? "—" : $"{last.RoePct:0.0}%")}、" +
                      $"资产负债率 {(last.DebtRatioPct is null ? "—" : $"{last.DebtRatioPct:0.0}%")}");
        }
        if (last.CashQuality is not null)
            parts.Add($"经营现金流 / 净利润 {last.CashQuality:0.00} 倍（{(last.CashQuality >= 1 ? "利润有现金支撑" : "利润的现金含量偏低，需结合应收与存货核对")}）");

        var text = string.Join("；", parts) + "。";
        text += a.Verdict switch
        {
            "规模扩张" => " 规则判断：近 N 年营收与归母净利润整体扩张，仍应结合现金流含金量、毛利率与同行增速验证。",
            "增长承压" => " 规则判断：最新年度环比或近 N 年区间趋势出现回落，需到年报附注、同行与行业周期里找原因。",
            "趋势平稳" => " 规则判断：增长趋势不明显，继续跟踪后续年度环比。",
            _ => string.Empty
        };
        text += " 数值来自公开年度财报（12-31 报告期），与本地 PDF 提取口径可能有细微差异，请以原表为准；不构成投资建议。";
        return text;
    }

    private static int ParseYear(string period)
    {
        var digits = period.Length >= 4 ? period[..4] : period;
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var year) ? year : 0;
    }

    private static double? Yoy(double? current, double? prior)
    {
        if (current is null || prior is null || prior == 0)
            return null;
        return Math.Round((current.Value - prior.Value) / Math.Abs(prior.Value) * 100, 1);
    }

    private static double? ChangePoints(double? current, double? prior)
        => current is null || prior is null ? null : Math.Round(current.Value - prior.Value, 1);

    private static double? PeriodChange(double? first, double? last)
    {
        if (first is null || last is null || first <= 0)
            return null;
        return Math.Round((last.Value / first.Value - 1) * 100, 1);
    }

    private static double? Cagr(double? first, double? last, int intervals)
    {
        if (intervals <= 0 || first is null || last is null || first <= 0 || last <= 0)
            return null;
        return Math.Round((Math.Pow(last.Value / first.Value, 1.0 / intervals) - 1) * 100, 1);
    }

    private static double? Round1(double? value) => value is null ? null : Math.Round(value.Value, 1);

    private static double? Round2(double? value) => value is null ? null : Math.Round(value.Value, 2);

    private static string Yi(double? value) => value is null ? "—" : string.Format(Cn, "{0:0.00} 亿元", value.Value / 1e8);

    private static string SignedPct(double? value) => value is null
        ? "—"
        : value.Value.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + "%";

    private static string SignedPoints(double? value) => value is null
        ? "—"
        : value.Value.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);
}
