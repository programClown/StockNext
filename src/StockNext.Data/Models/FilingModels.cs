namespace StockNext.Data.Models;

/// <summary>一份财报的来源与身份信息（本地 PDF 或巨潮网下载）。</summary>
public sealed class FilingSourceMeta
{
    /// <summary>local / cninfo</summary>
    public string Source { get; set; } = "local";
    public string SourceUrl { get; set; } = string.Empty;
    public string LocalPath { get; set; } = string.Empty;
    public string StockCode { get; set; } = string.Empty;
    public string StockName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Period { get; set; } = string.Empty;
    /// <summary>年度报告 / 半年度报告 / 第一季度报告 / 第三季度报告 / 财报。</summary>
    public string ReportType { get; set; } = string.Empty;
    public string FileHash { get; set; } = string.Empty;
}

/// <summary>三张表 / 补充资料里的一行。金额统一换算为“元”。</summary>
public sealed class StatementItem
{
    public string Label { get; set; } = string.Empty;
    public double? Current { get; set; }
    public double? Prior { get; set; }
    public string Note { get; set; } = string.Empty;
}

/// <summary>一张报表（合并资产负债表 / 合并利润表 / 合并现金流量表 / 补充资料）。</summary>
public sealed class StatementData
{
    public string Name { get; set; } = string.Empty;
    public string ShortName { get; set; } = string.Empty;
    public int StartPage { get; set; }
    public int EndPage { get; set; }
    /// <summary>原表单位：元 / 千元 / 万元；金额已换算为元，此处仅注明。</summary>
    public string Unit { get; set; } = "元";
    public List<StatementItem> Items { get; set; } = [];
}

/// <summary>从财报里提取的关键数字（未做任何估算，缺失为 null，金额单位：元）。</summary>
public sealed class FilingKeyMetrics
{
    // ---- 利润表 ----
    public double? TotalOperatingRevenue { get; set; }
    public double? TotalOperatingRevenuePrior { get; set; }
    public double? Revenue { get; set; }
    public double? RevenuePrior { get; set; }
    public double? OperatingCost { get; set; }
    public double? OperatingCostPrior { get; set; }
    public double? TaxesAndSurcharges { get; set; }
    public double? SellingExpenses { get; set; }
    public double? SellingExpensesPrior { get; set; }
    public double? AdminExpenses { get; set; }
    public double? AdminExpensesPrior { get; set; }
    public double? RndExpenses { get; set; }
    public double? FinanceExpenses { get; set; }
    public double? FinanceExpensesPrior { get; set; }
    public double? OtherIncome { get; set; }
    public double? InvestmentIncome { get; set; }
    public double? FairValueChange { get; set; }
    public double? CreditImpairment { get; set; }
    public double? AssetImpairment { get; set; }
    public double? AssetDisposalIncome { get; set; }
    public double? OperatingProfit { get; set; }
    public double? OperatingProfitPrior { get; set; }
    public double? NonOperatingIncome { get; set; }
    public double? NonOperatingExpense { get; set; }
    public double? ProfitTotal { get; set; }
    public double? ProfitTotalPrior { get; set; }
    public double? IncomeTax { get; set; }
    public double? NetProfit { get; set; }
    public double? NetProfitPrior { get; set; }
    public double? AttributableNetProfit { get; set; }
    public double? AttributableNetProfitPrior { get; set; }
    public double? MinorityProfit { get; set; }
    public double? BasicEps { get; set; }
    public double? BasicEpsPrior { get; set; }
    public double? DeductedNetProfit { get; set; }
    public double? DeductedNetProfitPrior { get; set; }
    public double? WeightedRoe { get; set; }
    public double? WeightedRoePrior { get; set; }

    // ---- 资产负债表 ----
    public double? MonetaryFunds { get; set; }
    public double? MonetaryFundsPrior { get; set; }
    public double? TradingFinAssets { get; set; }
    public double? NotesReceivable { get; set; }
    public double? AccountsReceivable { get; set; }
    public double? AccountsReceivablePrior { get; set; }
    public double? ReceivablesFinancing { get; set; }
    public double? Prepayments { get; set; }
    public double? PrepaymentsPrior { get; set; }
    public double? OtherReceivables { get; set; }
    public double? OtherReceivablesPrior { get; set; }
    public double? Inventory { get; set; }
    public double? InventoryPrior { get; set; }
    public double? LongTermReceivables { get; set; }
    public double? CurrentAssets { get; set; }
    public double? CurrentAssetsPrior { get; set; }
    public double? NonCurrentAssets { get; set; }
    public double? DebtInvestments { get; set; }
    public double? OtherDebtInvestments { get; set; }
    public double? OtherEquityInvestments { get; set; }
    public double? OtherNonCurrentFinAssets { get; set; }
    public double? LongTermEquityInvestments { get; set; }
    public double? InvestmentProperty { get; set; }
    public double? FixedAssets { get; set; }
    public double? FixedAssetsPrior { get; set; }
    public double? ConstructionInProgress { get; set; }
    public double? ConstructionInProgressPrior { get; set; }
    public double? ProjectMaterials { get; set; }
    public double? IntangibleAssets { get; set; }
    public double? IntangibleAssetsPrior { get; set; }
    public double? Goodwill { get; set; }
    public double? GoodwillPrior { get; set; }
    public double? LongTermPrepaidExpenses { get; set; }
    public double? LongTermPrepaidExpensesPrior { get; set; }
    public double? DeferredTaxAssets { get; set; }
    public double? DeferredTaxAssetsPrior { get; set; }
    public double? TotalAssets { get; set; }
    public double? TotalAssetsPrior { get; set; }
    public double? ShortTermBorrowing { get; set; }
    public double? NotesPayable { get; set; }
    public double? NotesPayablePrior { get; set; }
    public double? AccountsPayable { get; set; }
    public double? AccountsPayablePrior { get; set; }
    public double? ContractLiabilities { get; set; }
    public double? ContractLiabilitiesPrior { get; set; }
    public double? AdvanceReceipts { get; set; }
    public double? EmployeePayables { get; set; }
    public double? EmployeePayablesPrior { get; set; }
    public double? TaxesPayable { get; set; }
    public double? OtherPayables { get; set; }
    public double? CurrentLiabilities { get; set; }
    public double? CurrentLiabilitiesPrior { get; set; }
    public double? NonCurrentLiabilitiesDueWithin1Y { get; set; }
    public double? OtherCurrentLiabilities { get; set; }
    public double? LongTermBorrowing { get; set; }
    public double? BondsPayable { get; set; }
    public double? LeaseLiabilities { get; set; }
    public double? LongTermPayables { get; set; }
    public double? DeferredTaxLiabilities { get; set; }
    public double? NonCurrentLiabilities { get; set; }
    public double? TotalLiabilities { get; set; }
    public double? TotalLiabilitiesPrior { get; set; }
    public double? ShareCapital { get; set; }
    public double? CapitalReserve { get; set; }
    public double? SurplusReserve { get; set; }
    public double? UndistributedProfit { get; set; }
    public double? ParentEquity { get; set; }
    public double? ParentEquityPrior { get; set; }
    public double? MinorityEquity { get; set; }
    public double? TotalEquity { get; set; }
    public double? TotalEquityPrior { get; set; }

    // ---- 现金流量表 ----
    public double? CashFromSales { get; set; }
    public double? CashFromSalesPrior { get; set; }
    public double? CashPaidEmployees { get; set; }
    public double? CashPaidEmployeesPrior { get; set; }
    public double? NetOperatingCashFlow { get; set; }
    public double? NetOperatingCashFlowPrior { get; set; }
    public double? CashFromDisposalAssets { get; set; }
    public double? Capex { get; set; }
    public double? CapexPrior { get; set; }
    public double? NetInvestingCashFlow { get; set; }
    public double? NetInvestingCashFlowPrior { get; set; }
    public double? NetFinancingCashFlow { get; set; }
    public double? NetFinancingCashFlowPrior { get; set; }
    /// <summary>分配股利、利润或偿付利息支付的现金。</summary>
    public double? DividendsInterestPaid { get; set; }
    public double? DividendsInterestPaidPrior { get; set; }
    public double? NetCashIncrease { get; set; }
    public double? NetCashIncreasePrior { get; set; }
    public double? EndCash { get; set; }
    public double? EndCashPrior { get; set; }
    public double? BeginCash { get; set; }
    public double? DepreciationAmortization { get; set; }
    public double? DepreciationAmortizationPrior { get; set; }

    // ---- 董事会报告 / 重要提示 / 分红 ----
    public double? Employees { get; set; }
    public double? RndTotal { get; set; }
    public double? RndRevenueRatio { get; set; }
    public double? Top5CustomerRatio { get; set; }
    public double? DividendPer10 { get; set; }
    public double? DividendTotal { get; set; }
    public double? DividendPayoutRatio { get; set; }
    public double? NetProfitDeductedDiff { get; set; }
}

/// <summary>按书中的排除/警惕规则生成的一条结论。</summary>
public sealed class FilingCheck
{
    /// <summary>审计与重要提示 / 资产负债表 / 利润表 / 现金流量表 / 综合指标 / 舞弊信号 / 优质企业五条</summary>
    public string Category { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    /// <summary>good / info / warn / exclude</summary>
    public string Status { get; set; } = "info";
    /// <summary>书中的依据（章节 + 原书要点）。</summary>
    public string BookRef { get; set; } = string.Empty;
}

public sealed class FilingRatio
{
    public string Group { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Value { get; set; } = "—";
    public string Formula { get; set; } = string.Empty;
    public string Assessment { get; set; } = string.Empty;
    /// <summary>good / info / warn / exclude</summary>
    public string Status { get; set; } = "info";
}

/// <summary>现金流量表八种肖像（第四章第二节）。</summary>
public sealed class CashFlowPortrait
{
    /// <summary>经营 / 投资 / 筹资 的正负号，例如 "+--"。</summary>
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Assessment { get; set; } = string.Empty;
    /// <summary>good / info / warn / exclude</summary>
    public string Status { get; set; } = "info";
}

public sealed class FilingNote
{
    public string Title { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
}

/// <summary>重要提示里的三项"是/否"问答（第一章第四节）。空字符串表示未识别。</summary>
public sealed class FilingImportantFlags
{
    /// <summary>是否存在被控股股东及其他关联方非经营性占用资金情况：是 / 否 / 空。</summary>
    public string FundOccupation { get; set; } = string.Empty;
    /// <summary>是否存在违反规定决策程序对外提供担保的情况。</summary>
    public string IrregularGuarantee { get; set; } = string.Empty;
    /// <summary>是否存在半数以上董事无法保证年度报告内容的真实性、准确性和完整性。</summary>
    public string DirectorsCannotGuarantee { get; set; } = string.Empty;
}

/// <summary>
/// N 年环比：一个年度（12-31 报告期）的原始财务数据，来自 Tushare Pro 或新浪财经；
/// 金额单位为元，比率字段为百分数（如 91.18 表示 91.18%）。
/// </summary>
public sealed class FilingYearRaw
{
    /// <summary>报告期，如 20251231。</summary>
    public string Period { get; set; } = string.Empty;
    public double? TotalRevenue { get; set; }
    public double? NetProfit { get; set; }
    public double? AttributableNetProfit { get; set; }
    public double? DeductedNetProfit { get; set; }
    public double? OperatingCashFlow { get; set; }
    public double? TotalAssets { get; set; }
    public double? ParentEquity { get; set; }
    public double? MonetaryFunds { get; set; }
    public double? Inventory { get; set; }
    public double? BasicEps { get; set; }
    public double? GrossMarginPct { get; set; }
    public double? NetMarginPct { get; set; }
    public double? RoePct { get; set; }
    public double? DebtRatioPct { get; set; }
}

/// <summary>个股年度财务序列（filing_yoy.py 输出）；Rows 按报告期升序，最多 years + 1 个年度。</summary>
public sealed class FilingYearSeries
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Years { get; set; }
    /// <summary>tushare / sina / unavailable</summary>
    public string Source { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public List<FilingYearRaw> Rows { get; set; } = [];
}

/// <summary>N 年环比分析中的一年：年度数据 + 与上一年的环比。</summary>
public sealed class FilingYoyRow
{
    public int Year { get; set; }
    public string Period { get; set; } = string.Empty;
    public double? TotalRevenue { get; set; }
    /// <summary>营业总收入环比（%）。</summary>
    public double? RevenueYoyPct { get; set; }
    public double? AttributableNetProfit { get; set; }
    public double? NetProfitYoyPct { get; set; }
    public double? DeductedNetProfit { get; set; }
    public double? DeductedNetProfitYoyPct { get; set; }
    public double? OperatingCashFlow { get; set; }
    public double? OperatingCashFlowYoyPct { get; set; }
    public double? TotalAssets { get; set; }
    public double? TotalAssetsYoyPct { get; set; }
    public double? ParentEquity { get; set; }
    public double? ParentEquityYoyPct { get; set; }
    public double? MonetaryFunds { get; set; }
    public double? MonetaryFundsYoyPct { get; set; }
    public double? Inventory { get; set; }
    public double? InventoryYoyPct { get; set; }
    public double? GrossMarginPct { get; set; }
    /// <summary>毛利率较上年变动（百分点）。</summary>
    public double? GrossMarginChange { get; set; }
    public double? NetMarginPct { get; set; }
    public double? RoePct { get; set; }
    public double? DebtRatioPct { get; set; }
    public double? BasicEps { get; set; }
    /// <summary>经营活动现金流净额 ÷ 净利润（倍）。</summary>
    public double? CashQuality { get; set; }
}

/// <summary>财报近 N 年环比分析结果（含区间累计、年复合与规则判断）。</summary>
public sealed class FilingYoyAnalysis
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Years { get; set; }
    public string Source { get; set; } = string.Empty;
    public string SourceLabel { get; set; } = string.Empty;
    public DateTime GeneratedAt { get; set; } = DateTime.Now;
    public string StartPeriod { get; set; } = string.Empty;
    public string EndPeriod { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    /// <summary>按年度从新到旧排列。</summary>
    public List<FilingYoyRow> Rows { get; set; } = [];
    public double? RevenuePeriodChangePct { get; set; }
    public double? RevenueCagrPct { get; set; }
    public double? NetProfitPeriodChangePct { get; set; }
    public double? NetProfitCagrPct { get; set; }
    public double? OperatingCashFlowPeriodChangePct { get; set; }
    public double? OperatingCashFlowCagrPct { get; set; }
    public string Verdict { get; set; } = string.Empty;
    /// <summary>good / warn / info</summary>
    public string VerdictTone { get; set; } = "info";
    public string Summary { get; set; } = string.Empty;
}

/// <summary>一份财报的完整提取与按书分析结果；整份 JSON 落入 SQLite。</summary>
public sealed class FilingAnalysis
{
    public FilingSourceMeta Source { get; set; } = new();
    public DateTime AnalyzedAt { get; set; } = DateTime.Now;
    public string CompanyName { get; set; } = string.Empty;
    public string StockCode { get; set; } = string.Empty;
    public string StockName { get; set; } = string.Empty;
    public string ReportTitle { get; set; } = string.Empty;
    public string Period { get; set; } = string.Empty;
    public string ReportType { get; set; } = string.Empty;
    public string Auditor { get; set; } = string.Empty;
    public string AuditOpinion { get; set; } = string.Empty;
    public string AuditDate { get; set; } = string.Empty;
    public int PageCount { get; set; }
    public string Verdict { get; set; } = "需警惕";
    /// <summary>0–100，仅为本工具的排除法打分，不是买卖评级。</summary>
    public int Score { get; set; } = 100;
    public string VerdictReason { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public FilingKeyMetrics Metrics { get; set; } = new();
    public List<StatementData> Statements { get; set; } = [];
    public List<FilingCheck> Checks { get; set; } = [];
    public List<FilingRatio> Ratios { get; set; } = [];
    public List<FilingCheck> QualityConditions { get; set; } = [];
    public FilingImportantFlags ImportantFlags { get; set; } = new();
    public CashFlowPortrait? Portrait { get; set; }
    public List<FilingNote> ManagementNotes { get; set; } = [];
    /// <summary>导出到报告中心的 Markdown 正文。</summary>
    public string Markdown { get; set; } = string.Empty;

    public int ExcludeCount => Checks.Count(c => c.Status == "exclude");
    public int WarnCount => Checks.Count(c => c.Status == "warn");
    public int GoodCount => Checks.Count(c => c.Status == "good");
}

/// <summary>巨潮资讯网 topSearch 返回的股票条目。</summary>
public sealed class CninfoStockHit
{
    [System.Text.Json.Serialization.JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;
    [System.Text.Json.Serialization.JsonPropertyName("orgId")]
    public string OrgId { get; set; } = string.Empty;
    [System.Text.Json.Serialization.JsonPropertyName("zwjc")]
    public string Name { get; set; } = string.Empty;
    [System.Text.Json.Serialization.JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;
    [System.Text.Json.Serialization.JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;
}

public sealed class CninfoRawAnnouncement
{
    [System.Text.Json.Serialization.JsonPropertyName("announcementTitle")]
    public string AnnouncementTitle { get; set; } = string.Empty;
    [System.Text.Json.Serialization.JsonPropertyName("adjunctUrl")]
    public string AdjunctUrl { get; set; } = string.Empty;
    [System.Text.Json.Serialization.JsonPropertyName("announcementTime")]
    public long AnnouncementTime { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("secCode")]
    public string SecCode { get; set; } = string.Empty;
    [System.Text.Json.Serialization.JsonPropertyName("secName")]
    public string SecName { get; set; } = string.Empty;
    [System.Text.Json.Serialization.JsonPropertyName("category")]
    public string? Category { get; set; }
}

public sealed class CninfoQueryResponse
{
    [System.Text.Json.Serialization.JsonPropertyName("announcements")]
    public List<CninfoRawAnnouncement>? Announcements { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("totalRecordNum")]
    public int TotalRecordNum { get; set; }
}

/// <summary>巨潮资讯网公告条目。</summary>
public sealed class CninfoAnnouncement
{
    public string Title { get; set; } = string.Empty;
    public string AdjunctUrl { get; set; } = string.Empty;
    public DateTime Date { get; set; }
    public string Category { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public string StockCode { get; set; } = string.Empty;
    public string StockName { get; set; } = string.Empty;
}

/// <summary>本地解析请求（文件或巨潮下载后的本地路径）。</summary>
public sealed class FilingParseRequest
{
    public string PdfPath { get; set; } = string.Empty;
    public FilingSourceMeta Meta { get; set; } = new();
}
