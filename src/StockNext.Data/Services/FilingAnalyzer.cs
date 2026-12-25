using System.Globalization;
using StockNext.Data.Models;

namespace StockNext.Data.Services;

/// <summary>
/// 按《手把手教你读财报》（唐朝）的框架，把提取出来的报表数据变成：
/// 1. 财务指标（安全性 / 盈利能力 / 成长性 / 营运能力 / 杜邦分解）；
/// 2. 一条条"排除项 / 警示项 / 正面观察 / 信息"检查结果（每条都注明书中依据）；
/// 3. 现金流量表肖像与"优质企业 5 组数据"；
/// 4. 一个只用于排除法的初筛结论。不构成买卖建议。
/// </summary>
public static class FilingAnalyzer
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void Evaluate(FilingAnalysis a)
    {
        var m = a.Metrics;
        a.Checks.Clear();
        a.Ratios.Clear();
        a.QualityConditions.Clear();

        // ---------- 派生量 ----------
        double? revenue = Positive(m.Revenue) ?? Positive(m.TotalOperatingRevenue);
        double? revenuePrior = Positive(m.RevenuePrior) ?? Positive(m.TotalOperatingRevenuePrior);
        double? totalRevenue = Positive(m.TotalOperatingRevenue) ?? Positive(m.Revenue);
        double? totalRevenuePrior = Positive(m.TotalOperatingRevenuePrior) ?? Positive(m.RevenuePrior);
        var interestBearingDebt = Sum(m.ShortTermBorrowing, m.NonCurrentLiabilitiesDueWithin1Y, m.LongTermBorrowing,
            m.BondsPayable, m.LeaseLiabilities, m.LongTermPayables);
        var shortTermDebt = Sum(m.ShortTermBorrowing, m.NonCurrentLiabilitiesDueWithin1Y);
        var financialAssets = Sum(m.TradingFinAssets, m.DebtInvestments, m.OtherDebtInvestments, m.OtherNonCurrentFinAssets);
        var nonCoreAssets = Sum(m.TradingFinAssets, m.DebtInvestments, m.OtherDebtInvestments, m.OtherEquityInvestments,
            m.OtherNonCurrentFinAssets, m.InvestmentProperty);
        var receivables = Sum(m.NotesReceivable, m.AccountsReceivable, m.ReceivablesFinancing, m.OtherReceivables, m.LongTermReceivables);
        var productionAssets = Sum(m.FixedAssets, m.ConstructionInProgress, m.ProjectMaterials, m.IntangibleAssets);
        var totalAssets = Positive(m.TotalAssets);
        var totalAssetsPrior = Positive(m.TotalAssetsPrior);
        var totalEquity = Positive(m.TotalEquity);
        var totalEquityPrior = Positive(m.TotalEquityPrior);
        var parentEquity = Positive(m.ParentEquity);
        var parentEquityPrior = Positive(m.ParentEquityPrior);
        var netProfit = m.NetProfit;
        var netProfitPrior = m.NetProfitPrior;
        var attributable = m.AttributableNetProfit;
        var attributablePrior = m.AttributableNetProfitPrior;
        var ocf = m.NetOperatingCashFlow;
        var ocfPrior = m.NetOperatingCashFlowPrior;
        double? grossMargin = null, grossMarginPrior = null;
        if (revenue is not null && m.OperatingCost is not null && revenue > 0)
            grossMargin = (revenue - m.OperatingCost) / revenue;
        if (revenuePrior is not null && m.OperatingCostPrior is not null && revenuePrior > 0)
            grossMarginPrior = (revenuePrior - m.OperatingCostPrior) / revenuePrior;

        // 金融企业（银行 / 保险 / 券商）的资产负债与利润表科目和工商企业差异很大，先给出结构提示。
        if (m.CurrentAssets is null && m.Inventory is null && m.OperatingCost is null && m.Revenue is not null)
        {
            AddCheck(a, "报表结构", "工商企业报表结构提示", "info",
                "未提取到流动资产 / 存货 / 营业成本等工商企业科目：这份财报很可能是银行、保险或券商等金融企业，或版式特殊；书中框架主要面向工商企业，相关指标不适用或会缺失，判断时请以原表与金融行业口径为准。",
                "第一章第一节：财报是用来排除企业的；原书未涉及银行、保险等复杂行业的特殊科目。");
        }

        // ===============================================================
        // 一、审计意见与重要提示（第一章第四节）
        // ===============================================================
        var auditStatus = a.AuditOpinion switch
        {
            "标准无保留意见" or "无保留意见" => "good",
            "带强调事项段的无保留意见" => "warn",
            "" => "info",
            _ => "exclude"
        };
        var auditDetail = string.IsNullOrEmpty(a.AuditOpinion)
            ? (a.ReportType == "年度报告"
                ? "未在 PDF 中识别到审计意见表述；年报正常应有标准无保留意见的审计报告，请人工核对。"
                : $"{a.ReportType}通常无需审计，未识别到审计意见属正常。")
            : $"审计意见：{a.AuditOpinion}；会计师事务所：{(string.IsNullOrEmpty(a.Auditor) ? "未识别" : a.Auditor)}" +
              (string.IsNullOrEmpty(a.AuditDate) ? string.Empty : $"；报告日期 {a.AuditDate}");
        AddCheck(a, "审计与重要提示", "审计意见", auditStatus, auditDetail,
            "第一章第四节：只有“标准无保留意见”的审计报告才有阅读价值；会计师出具其他意见，直接把这家公司丢掉。");

        var flags = a.ImportantFlags;
        var flagYes = new List<string>();
        if (flags.FundOccupation == "是") flagYes.Add("存在控股股东及其他关联方非经营性占用资金");
        if (flags.IrregularGuarantee == "是") flagYes.Add("存在违反规定决策程序对外提供担保");
        if (flags.DirectorsCannotGuarantee == "是") flagYes.Add("半数以上董事无法保证年报真实性");
        var flagKnown = !string.IsNullOrEmpty(flags.FundOccupation) || !string.IsNullOrEmpty(flags.IrregularGuarantee) ||
                        !string.IsNullOrEmpty(flags.DirectorsCannotGuarantee);
        var flagDetail = flagYes.Count > 0
            ? "重要提示出现异常：" + string.Join("；", flagYes) + "。"
            : flagKnown
                ? $"资金占用：{Show(flags.FundOccupation)}；违规担保：{Show(flags.IrregularGuarantee)}；半数以上董事无法保证真实性：{Show(flags.DirectorsCannotGuarantee)}。"
                : "未在重要提示里识别到三项问答（可能版式不同或为季报），请人工核对。";
        AddCheck(a, "审计与重要提示", "重要提示三项问答", flagYes.Count > 0 ? "exclude" : flagKnown ? "good" : "info",
            flagDetail, "第一章第四节：重要提示中关于资金占用、违规担保与董事保证的异常说明必须高度重视；独董/监事跳出来说话也要警惕。");

        if (m.DividendPer10 is not null || m.DividendTotal is not null)
        {
            var payout = m.DividendPayoutRatio;
            var status = payout > 100 ? "warn" : "info";
            var detail = "本报告期分配预案：" +
                         (m.DividendPer10 is not null ? $"每 10 股派息 {m.DividendPer10:0.##} 元（含税）" : "派息方案未识别") +
                         (m.DividendTotal is not null ? $"，现金分红合计 {Yi(m.DividendTotal)}" : string.Empty) +
                         (payout is not null ? $"，占归母净利润 {payout:0.00}%" : string.Empty) + "。" +
                         (payout > 100 ? "分红金额超过当年归母净利润。" : string.Empty);
            AddCheck(a, "审计与重要提示", "利润分配预案", status, detail,
                "第一章第四节 & 第二章第五节：看到大额现金分红请多想一分钟——先大额分红再巨额融资的“飞去来器”型公司不少；分红也会让净资产下降、推高 ROE。");
        }

        // ===============================================================
        // 二、资产负债表（第二章）
        // ===============================================================
        if (totalAssets is not null && interestBearingDebt is not null)
        {
            var ratio = interestBearingDebt / totalAssets;
            var status = ratio > 0.6 ? "warn" : ratio > 0.3 ? "info" : "good";
            AddCheck(a, "资产负债表", "有息负债率（有息负债 / 总资产）", status,
                $"有息负债 {Yi(interestBearingDebt)}（短期借款、一年内到期的非流动负债、长期借款、应付债券、租赁负债、长期应付款），总资产 {Yi(totalAssets)}，有息负债率 {Pct(ratio)}。" +
                (ratio > 0.6 ? "超过六成，财务比较激进，宏观或行业突变时容易陷入困境。" : "低于三成，负债结构中经营性无息负债为主时压力较小。"),
                "第二章第六节：有价值的负债率是“有息负债 / 总资产”；有息负债超过总资产六成，企业算比较激进。");
        }

        if (interestBearingDebt is not null)
        {
            if (interestBearingDebt <= 0)
            {
                AddCheck(a, "资产负债表", "货币资金能否覆盖有息负债", "good",
                    $"无有息负债；货币资金 {Yi(m.MonetaryFunds)}。", "第二章第六节：稳健值得信任的公司，货币资金应能覆盖有息负债；无有息负债是最干净的状态。");
            }
            else if (m.MonetaryFunds is not null)
            {
                var cashCover = m.MonetaryFunds.Value / interestBearingDebt.Value;
                var expanded = (m.MonetaryFunds ?? 0) + (financialAssets ?? 0);
                var expandedCover = expanded / interestBearingDebt.Value;
                string status;
                string detail;
                if (cashCover >= 1)
                {
                    status = "good";
                    detail = $"货币资金 {Yi(m.MonetaryFunds)} ≥ 有息负债 {Yi(interestBearingDebt)}（覆盖 {cashCover:0.00} 倍）。";
                }
                else if (expandedCover >= 1)
                {
                    status = "warn";
                    detail = $"货币资金 {Yi(m.MonetaryFunds)} 不能单独覆盖有息负债 {Yi(interestBearingDebt)}（{cashCover:0.00} 倍）；加上交易性金融资产、债权投资等金融资产 {Yi(financialAssets)} 后合计覆盖 {expandedCover:0.00} 倍。";
                }
                else
                {
                    status = "exclude";
                    detail = $"货币资金 {Yi(m.MonetaryFunds)} 与金融资产合计 {Yi(expanded)} 仍不足以覆盖有息负债 {Yi(interestBearingDebt)}（覆盖 {expandedCover:0.00} 倍），存在偿债缺口。";
                }

                AddCheck(a, "资产负债表", "货币资金能否覆盖有息负债", status, detail,
                    "第二章第六节：货币资金/有息负债是刚性标准；至多放宽为（货币资金 + 金融资产净值）/ 有息负债 ≥ 1。");
            }
        }

        if (m.MonetaryFunds is not null && shortTermDebt is not null)
        {
            if (shortTermDebt > 0 && m.MonetaryFunds < shortTermDebt)
                AddCheck(a, "资产负债表", "货币资金与短期债务匹配", "warn",
                    $"货币资金 {Yi(m.MonetaryFunds)} < 短期有息债务（短期借款 + 一年内到期的非流动负债）{Yi(shortTermDebt)}，短期偿债可能吃紧。",
                    "第二章第一节：货币资金余额比短期负债小很多，可能代表公司有短期偿债危机。");
            else
                AddCheck(a, "资产负债表", "货币资金与短期债务匹配", "good",
                    $"货币资金 {Yi(m.MonetaryFunds)} ≥ 短期有息债务 {Yi(shortTermDebt)}，短期偿债压力小。",
                    "第二章第一节：货币资金需要与短期债务相匹配；与经营需要相匹配代表资金运用能力。");
        }

        if (m.MonetaryFunds is not null && interestBearingDebt is not null && totalAssets > 0)
        {
            var debtRatio = interestBearingDebt.Value / totalAssets.Value;
            if (interestBearingDebt > 0 && m.MonetaryFunds >= interestBearingDebt && debtRatio > 0.10)
                AddCheck(a, "资产负债表", "存贷双高排查", "warn",
                    $"账面货币资金 {Yi(m.MonetaryFunds)} 足以覆盖有息负债 {Yi(interestBearingDebt)}，却仍持有占总资产 {Pct(debtRatio)} 的有息负债；需核对受限资金、其他货币资金与利率水平，警惕资金被占用或虚构。",
                    "第二章第一节：货币资金充裕却借了很多有息甚至高息负债，是“事有反常必为妖”的排除准则之一。");
            else if (interestBearingDebt > 0 && m.MonetaryFunds >= interestBearingDebt && debtRatio > 0.03)
                AddCheck(a, "资产负债表", "存贷双高排查", "info",
                    $"货币资金 {Yi(m.MonetaryFunds)} ≥ 有息负债 {Yi(interestBearingDebt)}（有息负债率 {Pct(debtRatio)}），同时存在一定规模有息负债，留意借款利率与受限资金披露。",
                    "第二章第一节：有息负债与账面现金并存可能是正常资金调度，也可能是资金受限的信号，需要附注解释。");
        }

        double? currentRatio = null, quickRatio = null;
        if (m.CurrentAssets is not null && m.CurrentLiabilities is not null && m.CurrentLiabilities > 0)
        {
            currentRatio = m.CurrentAssets / m.CurrentLiabilities;
            quickRatio = m.CurrentAssets is not null && m.Inventory is not null
                ? (m.CurrentAssets - m.Inventory) / m.CurrentLiabilities
                : null;
            var status = currentRatio < 1 || (quickRatio is not null && quickRatio < 0.5)
                ? "warn"
                : currentRatio >= 2 && (quickRatio is null || quickRatio >= 1) ? "good" : "info";
            AddCheck(a, "资产负债表", "流动比率与速动比率", status,
                $"流动比率 {currentRatio:0.00}，速动比率 {(quickRatio is null ? "—" : quickRatio.Value.ToString("0.00", Inv))}（流动资产 {Yi(m.CurrentAssets)}，存货 {Yi(m.Inventory)}，流动负债 {Yi(m.CurrentLiabilities)}）。" +
                (status == "info" ? "教科书一般认为流动比率约 2、速动比率约 1 较理想。" : string.Empty),
                "第五章第二节：流动比率 = 流动资产 ÷ 流动负债；速动比率 =（流动资产 − 存货）÷ 流动负债；比率过高说明流动资产未有效利用，太低说明有短期偿债风险。");
        }

        if (productionAssets is not null && totalAssets > 0)
        {
            var ratio = productionAssets / totalAssets;
            var pretax = m.ProfitTotal;
            var pretaxReturn = pretax is not null && productionAssets > 0 ? pretax / productionAssets : null;
            var light = pretaxReturn is not null && pretaxReturn.Value > 0.12;
            var detail = $"生产资产（固定资产 + 在建工程 + 工程物资 + 无形资产）{Yi(productionAssets)}，占总资产 {Pct(ratio)}；" +
                         (pretaxReturn is not null
                             ? $"税前利润 / 生产资产 = {Pct(pretaxReturn)}（社会平均资本回报率的两倍毛估约 12%），偏向{(light ? "轻资产（利润主要来自生产资产之外的竞争优势）" : "重资产（利润高度依赖生产资产，需持续投入维护）")}。"
                             : "缺少利润总额，无法判断轻重模式。");
            AddCheck(a, "资产负债表", "生产资产占比与轻重模式", "info", detail,
                "第二章第六节：生产资产占总资产比例看结构；当年税前利润总额 / 生产资产显著高于社会平均资本回报率（约 12%）属于轻公司，反之属于重公司。");
        }

        if (receivables is not null && totalAssets > 0)
        {
            var ratio = receivables / totalAssets;
            var status = ratio > 0.5 ? "exclude" : ratio > 0.3 ? "warn" : ratio > 0.15 ? "info" : "good";
            AddCheck(a, "资产负债表", "应收类资产 / 总资产", status,
                $"应收类合计 {Yi(receivables)}（应收票据、应收账款、应收款项融资、其他应收款、长期应收款），占总资产 {Pct(ratio)}。" +
                (ratio > 0.3 ? "超过三成，书中视为严重；需拆分银行承兑汇票并核实账龄与坏账准备。" : "占比不高，产业链回款地位较好。"),
                "第二章第二节 & 第六章：应收类占比超过三成已经算严重；应收票据中的银行承兑汇票约等于打折的现金，计算时应剔除。");
        }

        if (m.OtherReceivables is not null && totalAssets > 0)
        {
            var ratio = m.OtherReceivables / totalAssets;
            var status = ratio > 0.01 ? "warn" : ratio > 0.005 ? "info" : "good";
            AddCheck(a, "资产负债表", "其他应收款 / 总资产", status,
                $"其他应收款 {Yi(m.OtherReceivables)}，占总资产 {Pct(ratio)}。" +
                (ratio > 0.005 ? "其他应收款是“垃圾筐”，优秀上市公司该科目通常极小甚至为零；金额大时先按资金被占用或调节报表对待。" : "金额很小，符合优秀上市公司的特征。"),
                "第二章第二节：其他应收款可能隐藏短期投资、转移资金、私设小金库或调节费用；优秀上市公司该科目数额极小甚至为零。");
        }

        if (m.Prepayments is not null && totalAssets > 0)
        {
            var ratio = m.Prepayments / totalAssets;
            var growth = GrowthRate(m.Prepayments, m.PrepaymentsPrior);
            var status = ratio > 0.05 || (growth > 0.5 && ratio > 0.01) ? "warn" : "good";
            AddCheck(a, "资产负债表", "预付款项", status,
                $"预付款项 {Yi(m.Prepayments)}，占总资产 {Pct(ratio)}" +
                (growth is not null ? $"，同比 {SignedPct(growth)}" : string.Empty) + "。" +
                (status == "warn" ? "预付款大增可能是资金通过预付款流出、再以收入流回的造假通道，需查明细与账龄。" : "预付款规模不大，未见明显异常。"),
                "第二章第二节：预付款大幅增长（尤其工程款、专利技术采购款）可能是造假资金出口；长时间挂账的预付款很可能名不副实。");
        }

        if (m.Inventory is not null)
        {
            var invGrowth = GrowthRate(m.Inventory, m.InventoryPrior);
            var costGrowth = GrowthRate(m.OperatingCost, m.OperatingCostPrior);
            if (invGrowth is not null && costGrowth is not null)
            {
                var status = invGrowth > costGrowth + 0.10 && invGrowth > 0.15 ? "warn" : "info";
                AddCheck(a, "资产负债表", "存货增速 vs 营业成本增速", status,
                    $"存货 {Yi(m.Inventory)}（同比 {SignedPct(invGrowth)}），营业成本同比 {SignedPct(costGrowth)}。" +
                    (status == "warn" ? "存货增长显著快于营业成本，可能通过虚构采购流出资金、加大生产摊薄成本或存货积压不计提跌价准备。" : "存货与营业成本增速大体匹配。"),
                    "第二章第二节 & 第八章：存货增长大幅超过营业成本增长且高于同行业，可能是在造假；加大生产摊薄固定成本也能虚增毛利率。");
            }
        }

        if (m.ConstructionInProgress is not null)
        {
            var cipGrowth = GrowthRate(m.ConstructionInProgress, m.ConstructionInProgressPrior);
            var cipToAssets = totalAssets > 0 ? m.ConstructionInProgress / totalAssets : null;
            var cipShareOfFixed = m.FixedAssets is not null && m.FixedAssets + m.ConstructionInProgress > 0
                ? m.ConstructionInProgress / (m.FixedAssets + m.ConstructionInProgress) : (double?)null;
            var status = (cipToAssets is not null && cipToAssets > 0.10) ||
                         (cipGrowth is not null && cipGrowth > 0.5 && (cipShareOfFixed is null || cipShareOfFixed > 0.15))
                ? "warn" : "info";
            AddCheck(a, "资产负债表", "在建工程", status,
                $"在建工程 {Yi(m.ConstructionInProgress)}" +
                (cipGrowth is not null ? $"（同比 {SignedPct(cipGrowth)}）" : string.Empty) +
                (cipToAssets is not null ? $"，占总资产 {Pct(cipToAssets)}" : string.Empty) +
                (cipShareOfFixed is not null ? $"，占“固定资产 + 在建工程”的 {Pct(cipShareOfFixed)}" : string.Empty) + "。" +
                (status == "warn" ? "在建工程规模大、增速快：关注是否迟迟不转固（避免折旧）、是否通过在建工程把资金转出去再以收入流回。" : "在建工程规模与增速未见明显异常；仍建议核对募集资金承诺项目的转固时间。"),
                "第二章第三节 & 第八章：在建工程大、迟迟不转固，可能为了少提折旧美化利润，或作为资金流出通道；刚刚转固不久又大修技改也是警惕信号。");
        }

        if (m.Goodwill is not null || m.GoodwillPrior is not null)
        {
            var goodwill = m.Goodwill ?? 0;
            var equityBase = parentEquity ?? totalEquity;
            var ratio = equityBase is not null && equityBase > 0 ? goodwill / equityBase : (double?)null;
            var status = ratio > 0.2 ? "warn" : ratio > 0.1 ? "info" : "good";
            AddCheck(a, "资产负债表", "商誉 / 归母净资产", status,
                goodwill <= 0
                    ? "商誉科目为零，没有因收购形成的大额商誉。"
                    : $"商誉 {Yi(goodwill)}，占归母净资产 {(ratio is null ? "—" : Pct(ratio))}。商誉只做减值测试不摊销，减值测试随意性大；可尝试把商誉当作资产重新折旧，看负债率是否仍可接受。",
                "第二章第三节：商誉不摊销、只做减值测试，进可攻退可守；经常并购并产生大额商誉的公司需要把商誉还原成资产重新审视。");
        }

        if (m.LongTermPrepaidExpenses is not null)
        {
            var ratio = totalAssets > 0 ? m.LongTermPrepaidExpenses / totalAssets : (double?)null;
            var growth = GrowthRate(m.LongTermPrepaidExpenses, m.LongTermPrepaidExpensesPrior);
            var status = (ratio > 0.02) || (growth > 0.5 && ratio > 0.005) ? "warn" : "info";
            AddCheck(a, "资产负债表", "长期待摊费用", status,
                $"长期待摊费用 {Yi(m.LongTermPrepaidExpenses)}" +
                (growth is not null ? $"（同比 {SignedPct(growth)}）" : string.Empty) +
                (ratio is not null ? $"，占总资产 {Pct(ratio)}" : string.Empty) + "。" +
                (status == "warn" ? "长期待摊费用大增，常是不恰当费用资本化的信号：把本应进利润表的费用装扮成资产。" : "规模不大；该科目没有变现价值，数字越大资产质量越差。"),
                "第二章第三节：将费用列入长期待摊费用，冒充资产，可以减少当期费用、增加当期利润，是游走于合法与非法边缘的常见报表调控手段。");
        }

        if (nonCoreAssets is not null && totalAssets > 0)
        {
            var ratio = nonCoreAssets / totalAssets;
            var status = ratio > 0.3 ? "warn" : ratio > 0.15 ? "info" : "good";
            AddCheck(a, "资产负债表", "非主业资产 / 总资产", status,
                $"交易性金融资产、债权投资、其他非流动金融资产、其他权益工具投资、投资性房地产合计 {Yi(nonCoreAssets)}，占总资产 {Pct(ratio)}。" +
                (ratio > 0.15 ? "金融/投资类资产占比不低：可能说明管理层在主业内找不到有吸引力的投资机会，或存在资金脱实向虚，需结合主营业务判断。" : "占比不高，注意力还在主业。"),
                "第二章第六节：非主业资产/总资产看公司是否把注意力放在擅长的领域；制造业把大量资金配置于金融资产、投资性房地产，说明行业内机会难找。");
        }

        // ===============================================================
        // 三、利润表（第三章）
        // ===============================================================
        if (grossMargin is not null)
        {
            var change = grossMarginPrior is not null ? grossMargin - grossMarginPrior : (double?)null;
            var status = grossMargin < 0.20 ? "warn" : grossMargin >= 0.40 ? "good" : "info";
            if (change is not null && Math.Abs(change.Value) > 0.05)
                status = "warn";
            var detail = $"毛利率 {Pct(grossMargin)}" +
                         (grossMarginPrior is not null ? $"（上期 {Pct(grossMarginPrior)}，变动 {SignedPct(change)}）" : string.Empty) +
                         $"；营业收入 {Yi(revenue)}，营业成本 {Yi(m.OperatingCost)}。" +
                         (grossMargin < 0.20
                             ? "毛利率低于 20%，处于高度竞争环境，书中建议留给高手或行业专业人士。"
                             : grossMargin >= 0.40
                                 ? "毛利率 40% 以上，通常具有某种持续竞争优势。"
                                 : "毛利率在 20%–40% 之间。") +
                         (change is not null && Math.Abs(change.Value) > 0.05
                             ? "同比变动超过 5 个百分点：需在附注和同行中找原因（提价、成本下降、产品结构变化），若无合理解释要警惕虚构高毛利业务收入，或存货积压导致单位成本下降。"
                             : string.Empty);
            AddCheck(a, "利润表", "毛利率", status, detail,
                "第三章第三节 & 第八章：毛利率 40% 以上通常有竞争优势、低于 20% 建议避开；毛利率显著高于同行且同比大幅波动时，先排除操纵财报的可能。");
        }

        double? expenseRatio = null, expenseToGross = null, expenseRatioPrior = null;
        if (totalRevenue is not null && totalRevenue > 0 && m.SellingExpenses is not null && m.AdminExpenses is not null)
        {
            var finance = m.FinanceExpenses ?? 0;
            var expenses = m.SellingExpenses.Value + m.AdminExpenses.Value + (finance > 0 ? finance : 0);
            expenseRatio = expenses / totalRevenue.Value;
            if (totalRevenuePrior is not null && totalRevenuePrior > 0 && m.SellingExpensesPrior is not null && m.AdminExpensesPrior is not null)
            {
                var financePrior = m.FinanceExpensesPrior ?? 0;
                var expensesPrior = m.SellingExpensesPrior.Value + m.AdminExpensesPrior.Value + (financePrior > 0 ? financePrior : 0);
                expenseRatioPrior = expensesPrior / totalRevenuePrior.Value;
            }

            var grossProfit = revenue is not null && m.OperatingCost is not null ? revenue - m.OperatingCost : null;
            if (grossProfit is not null && grossProfit > 0)
                expenseToGross = expenses / grossProfit;

            var status = expenseToGross is null ? "info"
                : expenseToGross > 0.70 ? "warn"
                : expenseToGross <= 0.30 ? "good" : "info";
            var detail = $"销售费用 {Yi(m.SellingExpenses)}、管理费用 {Yi(m.AdminExpenses)}、财务费用 {Yi(m.FinanceExpenses)}；" +
                         $"费用率（销售 + 管理 + 正财务费用）/ 营业总收入 = {Pct(expenseRatio)}" +
                         (expenseRatioPrior is not null ? $"（上期 {Pct(expenseRatioPrior)}）" : string.Empty) +
                         (expenseToGross is not null ? $"；费用占毛利润 {Pct(expenseToGross)}" + (expenseToGross <= 0.30 ? "（30% 以内，优秀）" : expenseToGross > 0.70 ? "（超过 70%，关注盈利能力）" : "（30%–70%，仍具一定竞争力）") : string.Empty) + "。" +
                         "费用变化趋势应与营业收入一致；若费用率突然大幅降低且显著低于同行，需怀疑报表操纵。";
            AddCheck(a, "利润表", "费用率与费用占毛利润", status, detail,
                "第三章第三节：老唐把正财务费用计入三费，负财务费用时只用（销售 + 管理费用）÷ 营业总收入；费用控制在毛利润 30% 以内优秀、超过 70% 通常不值得关注。");
        }

        if (m.OperatingProfit is not null && totalRevenue is not null && totalRevenue > 0)
        {
            var margin = m.OperatingProfit / totalRevenue;
            double? marginPrior = m.OperatingProfitPrior is not null && totalRevenuePrior > 0
                ? m.OperatingProfitPrior / totalRevenuePrior : null;
            var drop = marginPrior is not null ? margin - marginPrior : (double?)null;
            var status = margin < 0.05 ? "warn" : margin >= 0.20 ? "good" : "info";
            if (drop is not null && (drop < -0.03 || (marginPrior > 0 && drop / marginPrior < -0.15)))
                status = "warn";
            var detail = $"营业利润 {Yi(m.OperatingProfit)}，营业利润率 {Pct(margin)}" +
                         (marginPrior is not null ? $"（上期 {Pct(marginPrior)}，变动 {SignedPct(drop)}）" : string.Empty) + "。" +
                         (drop is not null && drop < -0.03 ? "营业利润率明显下滑，需对比同行与历史，分析是价格、成本还是费用造成。" : "营业利润是企业的核心利润，持续提高的营业利润率代表竞争力在提升。");
            AddCheck(a, "利润表", "营业利润率", status, detail,
                "第三章第三节：营业利润是利润表的核心数字，营业利润率 = 营业利润 ÷ 营业总收入；持续提高代表企业竞争力不断提高。");
        }

        var netMargin = netProfit is not null && totalRevenue is not null && totalRevenue > 0 ? netProfit / totalRevenue : (double?)null;

        if (m.NonOperatingIncome is not null || m.NonOperatingExpense is not null)
        {
            var nonOpNet = (m.NonOperatingIncome ?? 0) - (m.NonOperatingExpense ?? 0);
            if (m.ProfitTotal is not null && m.ProfitTotal != 0)
            {
                var ratio = Math.Abs(nonOpNet) / Math.Abs(m.ProfitTotal.Value);
                var status = ratio > 0.20 ? "warn" : ratio > 0.10 ? "warn" : ratio > 0.03 ? "info" : "good";
                AddCheck(a, "利润表", "营业外收支依赖度", status,
                    $"营业外收入 {Yi(m.NonOperatingIncome)}，营业外支出 {Yi(m.NonOperatingExpense)}，净额 {Yi(nonOpNet)}，占利润总额 {Pct(ratio)}。" +
                    (ratio > 0.10 ? "利润对营业外收支依赖较大：营业外收支偶发且不可持续，若常年靠它撑利润要高度警惕。" : "营业外收支影响有限。"),
                    "第三章第二节：营业外收支与经营无关且不可持续；数值不要太大，若利润主要来自营业外收支，往往是在打扮报表，建议直接用营业利润的 75% 看待净利润。");
            }
        }

        if (m.AttributableNetProfit is not null && m.DeductedNetProfit is not null && m.AttributableNetProfit != 0)
        {
            var nonRecurring = (m.AttributableNetProfit.Value - m.DeductedNetProfit.Value) / Math.Abs(m.AttributableNetProfit.Value);
            var status = Math.Abs(nonRecurring) > 0.5 ? "warn" : Math.Abs(nonRecurring) > 0.2 ? "warn" : "good";
            AddCheck(a, "利润表", "非经常性损益占比", status,
                $"归母净利润 {Yi(m.AttributableNetProfit)}，扣非归母净利润 {Yi(m.DeductedNetProfit)}，非经常性损益影响占比 {Pct(nonRecurring)}。" +
                (status == "warn" ? "扣非与归母差距较大，利润质量需打折，关注非经常性损益明细是否可持续。" : "归母与扣非利润接近，利润主要来自持续经营。"),
                "第三章第二节：营业外收支与一次性损益不可持续；扣非净利润更能反映主业盈利能力。");
        }

        // ===============================================================
        // 四、现金流量表（第四章）
        // ===============================================================
        if (ocf is not null)
        {
            if (ocf < 0)
            {
                AddCheck(a, "现金流量表", "经营现金流净额是否为正", "warn",
                    $"经营活动产生的现金流量净额为 {Yi(ocf)}（为负），企业入不敷出，需要筹钱度日（银行和控股类公司除外）。",
                    "第四章第三节：经营现金流净额为负的企业通常日子不好过，观察的首要任务是看它是否大于零，以及超过多少。");
            }
            else
            {
                AddCheck(a, "现金流量表", "经营现金流净额是否为正", "good",
                    $"经营活动产生的现金流量净额 {Yi(ocf)}（上期 {(ocfPrior is null ? "—" : Yi(ocfPrior))}），为正。" +
                    (m.DepreciationAmortization is not null
                        ? (ocf > m.DepreciationAmortization
                            ? $"高于折旧摊销 {Yi(m.DepreciationAmortization)}，不仅能补偿折旧摊销，还有余力为扩大再生产提供资金，具备潜在成长性。"
                            : $"低于折旧摊销 {Yi(m.DepreciationAmortization)}，现金流尚不足以完全补偿折旧摊销，更新升级能力偏弱。")
                        : string.Empty),
                    "第四章第三节：经营现金流净额大于零且大于折旧摊销，说明企业能补偿折旧摊销并为扩大再生产提供资金，具有潜在成长性。");
            }
        }

        if (netProfit is not null && netProfit > 0 && ocf is not null)
        {
            var quality = ocf / netProfit;
            double? qualityPrior = netProfitPrior is not null && netProfitPrior > 0 && ocfPrior is not null ? ocfPrior / netProfitPrior : null;
            var status = quality >= 1 && (qualityPrior is null || qualityPrior >= 1) ? "good"
                : quality < 0.5 || (quality < 0.8 && qualityPrior is not null && qualityPrior < 0.8) ? "warn"
                : "info";
            var detail = $"经营现金流净额 / 净利润 = {quality:0.00} 倍" +
                         (qualityPrior is not null ? $"（上期 {qualityPrior:0.00} 倍）" : string.Empty) +
                         $"；经营现金流 {Yi(ocf)}，净利润 {Yi(netProfit)}。" +
                         (quality >= 1 ? "净利润全部或大部分变成了真实现金（持续大于 1 是“印钞机”的重要特征）。"
                             : quality < 0.8 ? "利润的现金含量不足：可能是赊销卖货或存货积压，也可能是虚增利润（房地产行业因预收款模式不适用本指标）。"
                             : "现金含量一般，建议结合应收、存货变化继续观察。");
            AddCheck(a, "现金流量表", "净利润含金量（经营现金流净额 / 净利润）", status, detail,
                "第三章第三节 & 第四章第三节：经营现金流净额 ÷ 净利润，持续大于等于 1 是优秀企业的重要特征；连续数年远小于 1 要警惕利润造假（房地产不适用）。");
        }

        if (m.CashFromSales is not null && revenue is not null && revenue > 0)
        {
            var ratio = m.CashFromSales / revenue;
            double? ratioPrior = m.CashFromSalesPrior is not null && revenuePrior is not null && revenuePrior > 0
                ? m.CashFromSalesPrior / revenuePrior : null;
            var status = ratio < 0.8 ? "warn" : ratio >= 1 ? "good" : "info";
            if (ratio < 0.9 && ratioPrior is not null && ratioPrior < 0.9)
                status = "warn";
            var detail = $"销售商品、提供劳务收到的现金 {Yi(m.CashFromSales)}，营业收入 {Yi(revenue)}，比值 {ratio:0.00} 倍" +
                         (ratioPrior is not null ? $"（上期 {ratioPrior:0.00} 倍）" : string.Empty) + "。" +
                         "该现金含增值税，理想约为营业收入的 1.17 倍（若税率/结构不同会有偏差）；只要大于 1，说明绝大部分销售款项已经收到。" +
                         (ratio < 0.8 ? "当前比值明显偏低：大量款项可能被应收账款占用，或收入真实性存疑。" : string.Empty);
            AddCheck(a, "现金流量表", "销售收现比（销售收到现金 / 营业收入）", status, detail,
                "第四章第三节：销售商品、提供劳务收到的现金包含增值税，和营业收入对比；理想是 1.17 倍，只要大于 1 说明销售款基本收到；远小于 1 要警惕虚增收入。");
        }

        // 现金流肖像
        if (ocf is not null && m.NetInvestingCashFlow is not null && m.NetFinancingCashFlow is not null)
        {
            a.Portrait = BuildPortrait(ocf.Value, m.NetInvestingCashFlow.Value, m.NetFinancingCashFlow.Value);
            AddCheck(a, "现金流量表", $"现金流肖像：{a.Portrait.Code} {a.Portrait.Name}", a.Portrait.Status,
                a.Portrait.Description + " " + a.Portrait.Assessment,
                "第四章第二节：经营、投资、筹资三类现金流净额的正负组合共八种，分别对应妖精型、老母鸡型、蛮牛型、奶牛型、骗吃骗喝型、混吃等死型、赌徒型、大出血型。");
        }

        // 优质企业 5 组数据
        BuildQualityConditions(a, ocf, netProfit, m.CashFromSales, revenue, m.NetInvestingCashFlow,
            m.Capex, m.CashFromDisposalAssets, m.NetCashIncrease, m.DividendsInterestPaid, m.EndCash,
            interestBearingDebt, m.NotesReceivable);

        if (ocf is not null && m.Capex is not null)
        {
            var fcf = ocf - m.Capex;
            var status = fcf < 0 ? "warn" : "good";
            AddCheck(a, "现金流量表", "自由现金流（经营现金流净额 − 购建长期资产支付的现金）", status,
                $"自由现金流 {Yi(fcf)}（经营现金流净额 {Yi(ocf)} − 购建固定资产、无形资产和其他长期资产支付的现金 {Yi(m.Capex)}）。" +
                (fcf < 0 ? "资本开支超过经营现金流，投资依赖外部融资或存量现金；需确认所投项目回报率是否显著高于社会资金平均回报。" : "经营现金流足以覆盖资本开支，剩余现金可还债、分红或回购。"),
                "第四章第三节 & 第五章第三节：自由现金流 = 经营活动现金流入净额 − 维持/扩大经营必需的现金投入，是企业唯一真实的价值；老唐常用“经营现金流入净额 − 投资活动现金流出”毛估。");
        }

        if (m.DepreciationAmortization is not null && ocf is not null)
        {
            var cover = m.DepreciationAmortization > 0 ? ocf / m.DepreciationAmortization : (double?)null;
            if (cover is not null)
                a.Ratios.Add(new FilingRatio
                {
                    Group = "现金流量",
                    Name = "经营现金流 / 折旧摊销",
                    Value = cover.Value.ToString("0.00", Inv),
                    Formula = "经营现金流净额 ÷（固定资产折旧 + 使用权资产摊销 + 无形资产摊销 + 长期待摊费用摊销）",
                    Assessment = cover >= 1 ? "经营现金流覆盖折旧摊销且有余力扩张" : "经营现金流不足以完全补偿折旧摊销",
                    Status = cover >= 1 ? "good" : "info"
                });
        }

        if (m.NetInvestingCashFlow is not null && m.NetInvestingCashFlow > 0 && m.CashFromDisposalAssets is not null &&
            m.CashFromDisposalAssets / m.NetInvestingCashFlow > 0.3)
        {
            AddCheck(a, "现金流量表", "投资活动现金流入来源", "warn",
                $"投资活动现金流净额为 {Yi(m.NetInvestingCashFlow)}，其中处置固定资产、无形资产和其他长期资产收回的现金净额 {Yi(m.CashFromDisposalAssets)}，占投资净流入的 {Pct(m.CashFromDisposalAssets / m.NetInvestingCashFlow)}；投资流入可能主要靠变卖长期资产，需核实是否经营能力衰败。",
                "第四章第三节：投资活动现金流入里若有大量现金来自出售固定资产或其他长期资产，可能是经营能力衰败的标志。");
        }

        if (ocf is not null && ocf > 0 && m.AccountsPayable is not null && m.NotesPayable is not null)
        {
            var payableNow = m.AccountsPayable.Value + m.NotesPayable.Value;
            if (m.AccountsPayablePrior is not null && m.NotesPayablePrior is not null)
            {
                var payablesPrior = m.AccountsPayablePrior.Value + m.NotesPayablePrior.Value;
                var delta = payableNow - payablesPrior;
                if (delta > 0 && delta > ocf.Value * 0.5)
                    AddCheck(a, "现金流量表", "经营现金流是否依赖占用供应商资金", "warn",
                        $"应付账款 + 应付票据由 {Yi(payablesPrior)} 增至 {Yi(payableNow)}（增加 {Yi(delta)}），同期经营现金流净额 {Yi(ocf)}；现金流改善可能主要来自拖欠供应商货款，是资金链偏紧的信号。",
                        "第四章第三节：经营现金流净额为正，但主要因为应付账款和应付票据增加，可能意味着拖欠供应商货款，是资金链断裂前的异常征兆。");
            }
        }

        // ===============================================================
        // 五、成长性与综合指标（第五章）
        // ===============================================================
        var revenueGrowth = GrowthRate(m.Revenue, m.RevenuePrior) ?? GrowthRate(m.TotalOperatingRevenue, m.TotalOperatingRevenuePrior);
        var profitGrowth = GrowthRate(attributable, attributablePrior) ?? GrowthRate(m.NetProfit, m.NetProfitPrior);
        var ocfGrowth = GrowthRate(ocf, ocfPrior);
        if (revenueGrowth is not null || profitGrowth is not null)
        {
            string status;
            var parts = new List<string>();
            if (revenueGrowth is not null) parts.Add($"营业收入同比 {SignedPct(revenueGrowth)}");
            if (profitGrowth is not null) parts.Add($"归母净利润同比 {SignedPct(profitGrowth)}");
            if (ocfGrowth is not null) parts.Add($"经营现金流同比 {SignedPct(ocfGrowth)}");
            if (revenueGrowth < 0 && profitGrowth < 0)
            {
                status = "warn";
                parts.Add("营收与归母净利润双降，需与同行比较：若行业整体增长而公司独降，市场份额可能在缩小。");
            }
            else if (revenueGrowth > 0 && profitGrowth > 0)
            {
                status = "good";
                parts.Add("营收与利润同向增长。");
            }
            else
            {
                status = "info";
                if (revenueGrowth is < 0 && profitGrowth > 0) parts.Add("增收与增利背离，利润增长可能来自费用压缩、投资收益或一次性损益。");
                if (revenueGrowth > 0 && profitGrowth < 0) parts.Add("收入增长而利润下降，关注毛利率与费用变化。");
                if (revenueGrowth > 0 && ocfGrowth < -0.3) parts.Add("收入增长但经营现金流大幅下降，关注应收与存货。");
            }

            AddCheck(a, "综合指标", "成长性（营收 / 归母净利润 / 经营现金流）", status, string.Join("；", parts).TrimEnd('。') + "。",
                "第三章第三节 & 第五章第二节：首选营收持续增长的企业，但要防过度乐观；若公司增速低于行业平均，说明市场份额在缩小。");
        }

        double? roeComprehensive = null, roeParent = null;
        if (totalEquity is not null && totalEquityPrior is not null && totalEquityPrior > 0 && netProfit is not null)
            roeComprehensive = netProfit / ((totalEquity + totalEquityPrior) / 2);
        if (parentEquity is not null && parentEquityPrior is not null && parentEquityPrior > 0 && attributable is not null)
            roeParent = attributable / ((parentEquity + parentEquityPrior) / 2);
        if (roeComprehensive is not null || roeParent is not null)
        {
            var anchor = roeComprehensive ?? roeParent!.Value;
            var status = anchor < 0.15 ? "warn" : "good";
            var detail = "按平均净资产计算：" +
                         (roeComprehensive is not null ? $"全面 ROE {Pct(roeComprehensive)}（净利润 / 平均所有者权益）" : string.Empty) +
                         (roeParent is not null ? $"；归母 ROE {Pct(roeParent)}（归母净利润 / 平均归母净资产）" : string.Empty) +
                         (m.WeightedRoe is not null ? $"；财报披露加权平均净资产收益率 {m.WeightedRoe:0.00}%" : string.Empty) + "。" +
                         (status == "warn" ? "低于书中“先排除 ROE < 15% 企业”的门槛；除非企业处于投入期或行业周期底部，否则先排除。" : "高于 15% 的初筛门槛。");
            AddCheck(a, "综合指标", "净资产收益率 ROE", status, detail,
                "第一章第二节 & 第五章第二节：老唐先排除 ROE（净利润 ÷ 净资产）< 15% 的企业；ROE 是衡量企业盈利能力最重要的指标。");
        }

        // ---------- 指标表 ----------
        AddRatio(a, "盈利能力", "毛利率", grossMargin, v => Pct(v), "(营业收入 − 营业成本) ÷ 营业收入",
            grossMargin is null ? "缺少数据" : grossMargin >= 0.4 ? "40% 以上通常具持续竞争优势" : grossMargin < 0.2 ? "低于 20%，高度竞争" : "20%–40%",
            grossMargin is null ? "info" : grossMargin >= 0.4 ? "good" : grossMargin < 0.2 ? "warn" : "info");
        AddRatio(a, "盈利能力", "费用率", expenseRatio, v => Pct(v), "（销售费用 + 管理费用 + 正财务费用）÷ 营业总收入",
            expenseToGross is null ? "缺少数据" : expenseToGross <= 0.3 ? "费用占毛利润 30% 以内，优秀" : expenseToGross > 0.7 ? "费用占毛利润超 70%，关注" : "费用占毛利润 30%–70%",
            expenseToGross is null ? "info" : expenseToGross <= 0.3 ? "good" : expenseToGross > 0.7 ? "warn" : "info");
        AddRatio(a, "盈利能力", "营业利润率", m.OperatingProfit is not null && totalRevenue > 0 ? m.OperatingProfit / totalRevenue : null,
            v => Pct(v), "营业利润 ÷ 营业总收入", "利润表核心数字，持续提升代表竞争力增强", "info");
        AddRatio(a, "盈利能力", "净利率", netMargin, v => Pct(v), "净利润 ÷ 营业总收入", "每 1 元收入最终转化为净利润的比例", "info");
        AddRatio(a, "盈利能力", "ROE（平均净资产）", roeComprehensive, v => Pct(v), "净利润 ÷ 平均所有者权益", "书中 15% 初筛门槛", roeComprehensive is not null && roeComprehensive < 0.15 ? "warn" : "good");
        AddRatio(a, "盈利能力", "归母 ROE（平均归母净资产）", roeParent, v => Pct(v), "归母净利润 ÷ 平均归母净资产", "股东视角的净资产回报", roeParent is not null && roeParent < 0.15 ? "warn" : "good");
        AddRatio(a, "盈利能力", "总资产收益率 ROA", netProfit is not null && totalAssets is not null && totalAssetsPrior is not null && totalAssetsPrior > 0
            ? netProfit / ((totalAssets + totalAssetsPrior) / 2) : null, v => Pct(v), "净利润 ÷ 平均总资产", "剔除杠杆后的资产盈利能力", "info");

        AddRatio(a, "安全性", "资产负债率", totalAssets is not null && totalAssets > 0 && m.TotalLiabilities is not null ? m.TotalLiabilities / totalAssets : null,
            v => Pct(v), "负债总额 ÷ 资产总额", "教科书口径；更应看有息负债率", "info");
        AddRatio(a, "安全性", "有息负债率", totalAssets is not null && totalAssets > 0 && interestBearingDebt is not null ? interestBearingDebt / totalAssets : null,
            v => Pct(v), "有息负债 ÷ 总资产", "超过六成算激进", totalAssets is not null && totalAssets > 0 && interestBearingDebt is not null && interestBearingDebt / totalAssets > 0.6 ? "warn" : "info");
        AddRatio(a, "安全性", "货币资金 / 有息负债", interestBearingDebt is not null && interestBearingDebt > 0 && m.MonetaryFunds is not null ? m.MonetaryFunds / interestBearingDebt : null,
            v => v.ToString("0.00", Inv), "货币资金 ÷ 有息负债", "≥ 1 才算稳健覆盖",
            interestBearingDebt is not null && interestBearingDebt > 0 && m.MonetaryFunds is not null && m.MonetaryFunds < interestBearingDebt ? "warn" : "good");
        AddRatio(a, "安全性", "流动比率", currentRatio, v => v.ToString("0.00", Inv), "流动资产 ÷ 流动负债", "教科书理想值约 2", currentRatio is not null && currentRatio < 1 ? "warn" : "info");
        AddRatio(a, "安全性", "速动比率", quickRatio, v => v.ToString("0.00", Inv), "（流动资产 − 存货）÷ 流动负债", "教科书理想值约 1", quickRatio is not null && quickRatio < 0.5 ? "warn" : "info");

        AddRatio(a, "成长性", "营业收入同比", revenueGrowth, v => SignedPct(v), "（本期营业收入 − 上期）÷ 上期", "首选持续增长的企业", "info");
        AddRatio(a, "成长性", "归母净利润同比", profitGrowth, v => SignedPct(v), "（本期归母净利润 − 上期）÷ 上期", "关注增长是否伴随现金流", "info");
        AddRatio(a, "成长性", "扣非净利润同比", GrowthRate(m.DeductedNetProfit, m.DeductedNetProfitPrior), v => SignedPct(v), "（本期扣非归母净利润 − 上期）÷ 上期", "剔除一次性损益后的增长", "info");
        AddRatio(a, "成长性", "经营现金流同比", ocfGrowth, v => SignedPct(v), "（本期经营现金流净额 − 上期）÷ 上期", "与净利润增速对照", "info");

        // 营运能力（以期末余额简化，因仅有本期与上期两期资产负债表）
        if (m.AccountsReceivable is not null && m.AccountsReceivablePrior is not null && m.AccountsReceivablePrior > 0 && revenue is not null)
        {
            var avgAr = (m.AccountsReceivable + m.AccountsReceivablePrior) / 2;
            var turnover = avgAr > 0 ? revenue / avgAr : (double?)null;
            var priorTurnover = revenuePrior is not null && m.AccountsReceivablePrior > 0 ? revenuePrior / m.AccountsReceivablePrior : (double?)null;
            AddRatio(a, "营运能力", "应收账款周转率（次）", turnover, v => v.ToString("0.0", Inv), "营业收入 ÷ 平均应收账款",
                priorTurnover is null ? "缺少上期营业收入" : turnover >= priorTurnover ? "周转加快或稳定" : "周转放缓：收入增长可能伴随放宽信用政策",
                priorTurnover is not null && turnover < priorTurnover * 0.9 ? "warn" : "info");
        }

        if (m.Inventory is not null && m.InventoryPrior is not null && m.InventoryPrior > 0 && m.OperatingCost is not null)
        {
            var avgInv = (m.Inventory + m.InventoryPrior) / 2;
            var turnover = avgInv > 0 ? m.OperatingCost / avgInv : (double?)null;
            var priorTurnover = m.OperatingCostPrior is not null && m.InventoryPrior > 0 ? m.OperatingCostPrior / m.InventoryPrior : (double?)null;
            var falling = priorTurnover is not null && turnover < priorTurnover;
            var marginRising = grossMargin is not null && grossMarginPrior is not null && grossMargin > grossMarginPrior + 0.01;
            var status = falling && marginRising ? "exclude" : (priorTurnover is not null && turnover < priorTurnover * 0.85) ? "warn" : "info";
            AddRatio(a, "营运能力", "存货周转率（次）", turnover, v => v.ToString("0.0", Inv), "营业成本 ÷ 平均存货",
                priorTurnover is null ? "缺少上期营业成本" : falling ? (marginRising ? "存货周转率下降且毛利率上升——书中视为明显警示信号" : "存货周转放缓") : "存货周转加快或稳定",
                status);
            if (falling && marginRising)
                AddCheck(a, "舞弊信号", "存货周转率下降 + 毛利率上升", "exclude",
                    $"存货周转率由约 {priorTurnover:0.0} 次降至 {turnover:0.0} 次，同时毛利率由 {Pct(grossMarginPrior)} 升至 {Pct(grossMargin)}。产品滞销时毛利率本应下降，二者同向背离很可能是在造假（虚增收入/加大生产摊薄成本/不计提跌价）。",
                    "第八章第二节：存货周转率明显下降，却同时伴生毛利率的显著上升，投资者基本可以按照造假对待。");
        }

        if (m.FixedAssets is not null && revenue is not null && m.FixedAssets > 0)
            AddRatio(a, "营运能力", "固定资产周转率", revenue / m.FixedAssets, v => v.ToString("0.00", Inv), "营业收入 ÷ 固定资产净值（期末）", "反映重资产/轻资产属性", "info");
        if (totalAssets is not null && totalAssetsPrior is not null && totalAssetsPrior > 0 && revenue is not null)
            AddRatio(a, "营运能力", "总资产周转率", revenue / ((totalAssets + totalAssetsPrior) / 2), v => v.ToString("0.00", Inv), "营业收入 ÷ 平均总资产", "杜邦分解之二：管理层资产运用效率", "info");

        // 杜邦分解
        if (netMargin is not null && totalAssets is not null && totalAssetsPrior is not null && totalAssetsPrior > 0 && revenue is not null)
        {
            var assetTurnover = revenue / ((totalAssets + totalAssetsPrior) / 2);
            var avgEquity = totalEquity is not null && totalEquityPrior is not null ? (totalEquity + totalEquityPrior) / 2 : null;
            var avgAssets = (totalAssets + totalAssetsPrior) / 2;
            if (avgEquity is not null && avgEquity > 0)
            {
                var leverage = avgAssets / avgEquity;
                AddRatio(a, "杜邦分解", "净利率", netMargin, v => Pct(v), "净利润 ÷ 营业收入", "茅台模式：产品净利润率", "info");
                AddRatio(a, "杜邦分解", "总资产周转率", assetTurnover, v => v.ToString("0.00", Inv), "营业收入 ÷ 平均总资产", "沃尔玛模式：营运能力", "info");
                AddRatio(a, "杜邦分解", "权益乘数", leverage, v => v.ToString("0.00", Inv), "平均总资产 ÷ 平均净资产", "银行模式：杠杆（高杠杆最脆弱）", leverage > 3 ? "warn" : "info");
                AddRatio(a, "杜邦分解", "ROE（杜邦）", netMargin * assetTurnover * leverage, v => Pct(v), "净利率 × 总资产周转率 × 权益乘数", "三项驱动拆解盈利能力来源", "info");
            }
        }

        // ===============================================================
        // 六、舞弊信号（第八章）
        // ===============================================================
        if (m.AccountsReceivable is not null && m.AccountsReceivablePrior is not null && m.AccountsReceivablePrior > 0)
        {
            var arGrowth = m.AccountsReceivable / m.AccountsReceivablePrior - 1;
            if (revenueGrowth is not null && totalAssets > 0 && m.AccountsReceivable / totalAssets > 0.01 &&
                arGrowth > revenueGrowth + 0.10 && arGrowth > 0.15)
                AddCheck(a, "舞弊信号", "应收账款增速显著快于营收", "warn",
                    $"应收账款由 {Yi(m.AccountsReceivablePrior)} 增至 {Yi(m.AccountsReceivable)}（同比 {SignedPct(arGrowth)}），快于营业收入增速 {SignedPct(revenueGrowth)}。可能临时放宽信用政策，也可能提前确认或虚构收入。",
                    "第二章第二节 & 第八章第二节：应收账款大幅增长且增幅超过同期收入增幅，或周转率低于同行并下降，可能预示财报操纵。");
        }

        if (m.AssetImpairment is not null || m.CreditImpairment is not null)
        {
            var impairment = Math.Abs(m.AssetImpairment ?? 0) + Math.Abs(m.CreditImpairment ?? 0);
            if (totalAssets is not null && totalAssets > 0 && impairment / totalAssets > 0.05)
                AddCheck(a, "舞弊信号", "大额资产/信用减值损失", "warn",
                    $"资产减值损失与信用减值损失合计影响约 {Yi(impairment)}，占总资产 {Pct(impairment / totalAssets)}。大额减值可能是“洗大澡”做低利润基数、为以后转回或释放折旧腾空间，也可能是承认以前决策失误。",
                    "第三章第二节 & 第八章第一节：大额资产减值损失是管理层自我打脸的行为艺术；多提以减少当期利润、以后转回增加后期利润是常见调节手法。");
        }

        // E：其他应收款、预付款、存货、在建工程、商誉、长期待摊等已分别列为检查项。
        // 有息负债以外，交叉校验一次会计恒等式，数据抽取残缺时不报错。
        if (m.TotalAssets is not null && m.TotalLiabilities is not null && totalEquity is not null &&
            Math.Abs(m.TotalAssets.Value - m.TotalLiabilities.Value - totalEquity.Value) > Math.Max(1.0, Math.Abs(m.TotalAssets.Value) * 0.001))
        {
            AddCheck(a, "数据校验", "会计恒等式（资产 = 负债 + 所有者权益）", "info",
                $"提取到资产总计 {Yi(m.TotalAssets)}、负债合计 {Yi(m.TotalLiabilities)}、所有者权益合计 {Yi(totalEquity)}，存在差额 {Yi(m.TotalAssets - m.TotalLiabilities - totalEquity)}；可能有个别科目未识别或 PDF 版式差异，请对照原表核对。",
                "第一章第二节：这是入门时知道的会计第一恒等式：你控制的 = 你借的 + 你拥有的。");
        }

        // ---------- 结论 ----------
        var excludeCount = a.Checks.Count(c => c.Status == "exclude");
        var warnCount = a.Checks.Count(c => c.Status == "warn");
        var goodCount = a.Checks.Count(c => c.Status == "good");
        var qualityWarn = a.QualityConditions.Count(c => c.Status == "warn");
        var score = 100 - 30 * excludeCount - 8 * warnCount - 2 * qualityWarn;
        score = Math.Clamp(score, 0, 100);
        a.Score = score;
        a.Verdict = excludeCount > 0 || score < 55 ? "排除" : score < 80 || warnCount >= 4 ? "需警惕" : "通过初筛";
        var topReasons = a.Checks.Where(c => c.Status == "exclude").Select(c => c.Title)
            .Concat(a.Checks.Where(c => c.Status == "warn").Select(c => c.Title)).Take(4).ToList();
        a.VerdictReason = a.Verdict switch
        {
            "排除" => $"出现 {excludeCount} 项排除级信号" + (topReasons.Count > 0 ? "：" + string.Join("；", topReasons) : string.Empty) + "。按书中“财报是用来排除企业的”，建议直接放弃。",
            "需警惕" => $"出现 {warnCount} 项警示信号" + (topReasons.Count > 0 ? "：" + string.Join("；", topReasons) : string.Empty) + "。需要到附注 / 同行数据里找解释，解释不清则排除。",
            _ => $"未触发排除级规则（{goodCount} 项正面观察，{warnCount} 项提示）。只是“通过初筛”，下一步应读附注、董事会报告并对比同行。"
        };
        a.Summary = $"{a.StockName} {(string.IsNullOrEmpty(a.Period) ? a.ReportTitle : a.Period)}：{a.Verdict}（{score} 分） · 排除 {excludeCount} · 警示 {warnCount} · 正面 {goodCount}";
    }

    // ------------------------------------------------------------------ 现金流肖像与优质企业五条

    private static CashFlowPortrait BuildPortrait(double ocf, double icf, double fcf)
    {
        var code = (ocf >= 0 ? "+" : "-") + (icf >= 0 ? "+" : "-") + (fcf >= 0 ? "+" : "-");
        return code switch
        {
            "+++" => new CashFlowPortrait { Code = code, Name = "妖精型", Status = "warn",
                Description = "经营、投资、筹资三项现金全部净流入，企业“日进斗金”。",
                Assessment = "事反必妖：要么即将展开大规模对内对外投资、正在筹本钱（类型 3 的序曲），要么借着上市公司躯壳搞钱转给关联方；找不到合理解释就远离。" },
            "++-" => new CashFlowPortrait { Code = code, Name = "老母鸡型", Status = "good",
                Description = "经营流入 + 投资流入，筹资流出（还债或回报股东）。",
                Assessment = "如果投资流入不是变卖家当而是先前投资的股利/利息，且两项流入覆盖筹资流出，就是一只稳定产现金的老母鸡；只要低市盈率、高股息率，值得拥有。成长已是过去式。" },
            "+-+" => new CashFlowPortrait { Code = code, Name = "蛮牛型", Status = "info",
                Description = "经营流入 + 投资流出 + 筹资流入：把经营挣的钱和借来/募来的钱一起投入新项目。",
                Assessment = "扩张急切，项目前景是首要考量；还要判断经营与筹资流入能否支撑到项目产生现金，债务期限是否覆盖。债筹说明有信心，股权筹资要问为何借不到钱。" },
            "+--" => new CashFlowPortrait { Code = code, Name = "奶牛型", Status = "good",
                Description = "经营流入，投资流出（扩张），筹资流出（还债或分红）。",
                Assessment = "靠经营现金流同时支撑投资、还债和分红，是优质成长奶牛；可持续的关键是经营流入 > 投资流出 + 不含分红的筹资流出。若为负，随时可能变身“蛮牛型”。" },
            "-++" => new CashFlowPortrait { Code = code, Name = "骗吃骗喝型", Status = "warn",
                Description = "经营流出，投资流入 + 筹资流入。",
                Assessment = "若投资流入靠变卖家当，就是混吃等死还多一条借钱的路；若投资流入是前期投资的分红，相当于经营现金流为正，结果凑成三个“+”，按妖精型看待。" },
            "-+-" => new CashFlowPortrait { Code = code, Name = "混吃等死型 / 坐吃山空型", Status = "warn",
                Description = "经营流出，投资流入，筹资流出。",
                Assessment = "生意亏钱、债主逼债，好在投资还有钱收。先看投资流入是否靠变卖家当，再看“现金及现金等价物净增加额”是否为正，否则就是坐吃山空。" },
            "--+" => new CashFlowPortrait { Code = code, Name = "赌徒型", Status = "exclude",
                Description = "经营流出，投资流出，筹资流入。",
                Assessment = "做生意收不到钱，靠筹资度日，还不忘继续下注。除了项目前景，还要看赌徒的人品和赌运；书中态度明确：强烈建议远离。" },
            _ => new CashFlowPortrait { Code = code, Name = "大出血型", Status = "exclude",
                Description = "经营、投资、筹资三项全部净流出。",
                Assessment = "大出血型企业，必须迅速堵住出血点或寻找外部输血。看见它，记得亲切地说一声“滚”。" }
        };
    }

    private static void BuildQualityConditions(FilingAnalysis a, double? ocf, double? netProfit, double? cashFromSales,
        double? revenue, double? netInvesting, double? capex, double? disposal, double? netCashIncrease, double? dividendsPaid,
        double? endCash, double? interestBearingDebt, double? notesReceivable)
    {
        // (1) 经营活动产生的现金流量净额 > 净利润 > 0
        string status; string detail;
        if (ocf is not null && netProfit is not null)
        {
            var ok = ocf > netProfit && netProfit > 0;
            status = ok ? "good" : "warn";
            detail = $"经营现金流净额 {Yi(ocf)} vs 净利润 {Yi(netProfit)} → {(ok ? "满足" : "不满足")}（经营现金流 > 净利润 > 0）";
        }
        else
        {
            status = "info";
            detail = "缺少经营现金流或净利润，无法判断。";
        }

        a.QualityConditions.Add(new FilingCheck
        {
            Category = "优质企业五条", Title = "① 经营现金流净额 > 净利润 > 0", Status = status, Detail = detail,
            BookRef = "第四章第三节：找到优质企业先看这 5 组数据，标准需要数年持续满足，而非只看一年。"
        });

        // (2) 销售商品、提供劳务收到的现金 ≥ 营业收入
        if (cashFromSales is not null && revenue is not null)
        {
            var ok = cashFromSales >= revenue;
            a.QualityConditions.Add(new FilingCheck
            {
                Category = "优质企业五条", Title = "② 销售收到现金 ≥ 营业收入", Status = ok ? "good" : "warn",
                Detail = $"销售商品、提供劳务收到的现金 {Yi(cashFromSales)} vs 营业收入 {Yi(revenue)}（{cashFromSales / revenue:0.00} 倍）→ {(ok ? "满足" : "不满足")}",
                BookRef = "第四章第三节：销售商品、提供劳务收到的现金 ≥ 营业收入。"
            });
        }
        else
        {
            a.QualityConditions.Add(new FilingCheck
            {
                Category = "优质企业五条", Title = "② 销售收到现金 ≥ 营业收入", Status = "info",
                Detail = "缺少销售收到现金或营业收入数据。", BookRef = "第四章第三节。"
            });
        }

        // (3) 投资活动现金流净额 < 0，且主要是投入新项目
        if (netInvesting is not null)
        {
            var newProject = disposal is null || capex is null || capex > disposal;
            var ok = netInvesting < 0 && newProject;
            a.QualityConditions.Add(new FilingCheck
            {
                Category = "优质企业五条", Title = "③ 投资现金流净额为负且用于新项目", Status = ok ? "good" : "warn",
                Detail = $"投资活动现金流净额 {Yi(netInvesting)}；购建长期资产支付 {Yi(capex)}，处置长期资产收回 {Yi(disposal)} → {(ok ? "满足" : netInvesting >= 0 ? "投资净流出为负（净流入，扩张放缓或收缩）" : "需确认是否靠变卖家当")}",
                BookRef = "第四章第三节：投资活动产生的现金流量净额 < 0，且主要是投入新项目，而非用于维持原有生产能力。"
            });
        }
        else
        {
            a.QualityConditions.Add(new FilingCheck
            {
                Category = "优质企业五条", Title = "③ 投资现金流净额为负且用于新项目", Status = "info",
                Detail = "缺少投资活动现金流数据。", BookRef = "第四章第三节。"
            });
        }

        // (4) 现金及现金等价物净增加额 > 0（可放宽为排除分红因素）
        if (netCashIncrease is not null)
        {
            var ok = netCashIncrease > 0;
            var relaxed = !ok && dividendsPaid is not null && netCashIncrease + dividendsPaid > 0;
            a.QualityConditions.Add(new FilingCheck
            {
                Category = "优质企业五条", Title = "④ 现金及现金等价物净增加额 > 0", Status = ok ? "good" : relaxed ? "info" : "warn",
                Detail = $"净增加额 {Yi(netCashIncrease)}" +
                         (dividendsPaid is not null ? $"；加回分配股利/利润或偿付利息支付的现金 {Yi(dividendsPaid)} 后为 {Yi(netCashIncrease + dividendsPaid)}" : string.Empty) +
                         $" → {(ok ? "满足" : relaxed ? "直接不满足，但排除分红因素后满足（书中允许放宽）" : "不满足")}",
                BookRef = "第四章第三节：现金及现金等价物净增加额 > 0，可放宽为排除分红因素，该科目 > 0。"
            });
        }
        else
        {
            a.QualityConditions.Add(new FilingCheck
            {
                Category = "优质企业五条", Title = "④ 现金及现金等价物净增加额 > 0", Status = "info",
                Detail = "缺少现金及现金等价物净增加额数据。", BookRef = "第四章第三节。"
            });
        }

        // (5) 期末现金及现金等价物余额 ≥ 有息负债（可放宽 + 应收票据中的银行承兑汇票）
        if (endCash is not null && interestBearingDebt is not null)
        {
            var ok = endCash >= interestBearingDebt;
            var relaxed = !ok && notesReceivable is not null && endCash + notesReceivable >= interestBearingDebt;
            a.QualityConditions.Add(new FilingCheck
            {
                Category = "优质企业五条", Title = "⑤ 期末现金及现金等价物 ≥ 有息负债", Status = ok ? "good" : relaxed ? "info" : "warn",
                Detail = $"期末现金及现金等价物 {Yi(endCash)}，有息负债 {Yi(interestBearingDebt)}" +
                         (relaxed ? $"；放宽加上应收票据 {Yi(notesReceivable)} 后可覆盖（注：未拆分银行承兑汇票）" : string.Empty) +
                         $" → {(ok ? "满足" : relaxed ? "直接不满足，放宽后满足" : "不满足")}",
                BookRef = "第四章第三节：期末现金及现金等价物余额 ≥ 有息负债；可放宽为期末现金及现金等价物 + 应收票据中的银行承兑汇票 > 有息负债。"
            });
        }
        else
        {
            a.QualityConditions.Add(new FilingCheck
            {
                Category = "优质企业五条", Title = "⑤ 期末现金及现金等价物 ≥ 有息负债", Status = "info",
                Detail = "缺少期末现金及现金等价物或有息负债数据。", BookRef = "第四章第三节。"
            });
        }
    }

    // ------------------------------------------------------------------ 小工具

    private static void AddCheck(FilingAnalysis a, string category, string title, string status, string detail, string bookRef)
        => a.Checks.Add(new FilingCheck { Category = category, Title = title, Status = status, Detail = detail, BookRef = bookRef });

    private static void AddRatio(FilingAnalysis a, string group, string name, double? value, Func<double, string> format,
        string formula, string assessment, string status)
        => a.Ratios.Add(new FilingRatio
        {
            Group = group, Name = name, Value = value is null ? "—" : format(value.Value),
            Formula = formula, Assessment = assessment, Status = status
        });

    private static double? Positive(double? value) => value is > 0 ? value : null;

    private static double? Sum(params double?[] values)
    {
        double sum = 0;
        var any = false;
        foreach (var v in values)
        {
            if (v is null) continue;
            sum += v.Value;
            any = true;
        }

        return any ? sum : null;
    }

    private static double? GrowthRate(double? current, double? prior)
    {
        if (current is null || prior is null || prior <= 0)
            return null;
        return (current.Value - prior.Value) / prior.Value;
    }

    private static string Pct(double? value) => value is null ? "—" : $"{value.Value * 100:0.00}%";

    private static string SignedPct(double? value) => value is null ? "—" : $"{(value.Value >= 0 ? "+" : string.Empty)}{value.Value * 100:0.00}%";

    private static string Yi(double? value) => value is null ? "—" : $"{value.Value / 1e8:0.00} 亿";

    private static string Show(string value) => string.IsNullOrEmpty(value) ? "未识别" : value;
}
