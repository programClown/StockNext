using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using StockNext.Data.Models;

namespace StockNext.Data.Services;

/// <summary>
/// 从文字型 PDF 年报里按《手把手教你读财报》的框架提取：
/// 审计意见 / 重要提示 / 三张报表（合并口径）/ 现金流量表补充资料 / 主要会计数据与财务指标 /
/// 董事会报告里的分红、研发、客户集中度、员工等要点。
/// 只做"文本规则抽取"，识别不到的科目保持 null，由 <see cref="FilingAnalyzer"/> 决定是否跳过判断。
/// </summary>
public static partial class FilingParser
{
    private sealed record ParsedRow(string Label, string Note, List<double> Amounts, int Page);

    private sealed class StatementSpec
    {
        public required string Heading { get; init; }
        public required string Name { get; init; }
        public required string ShortName { get; init; }
        /// <summary>规范化标签 -> 指标键（多个写法用 | 分隔在同一键下）。</summary>
        public required Dictionary<string, string> Aliases { get; init; }
    }

    private static readonly string[] StatementHeadings =
    [
        "合并资产负债表", "母公司资产负债表", "合并利润表", "母公司利润表",
        "合并现金流量表", "母公司现金流量表", "合并所有者权益变动表", "母公司所有者权益变动表",
        "合并所有者权益（或股东权益）变动表", "母公司所有者权益（或股东权益）变动表"
    ];

    private static readonly Regex MoneyRx = new(
        @"(?<![0-9A-Za-z,.\-])-?\d{1,3}(?:,\d{3})+(?:\.\d{1,2})?(?![0-9])" +
        @"|(?<![0-9A-Za-z,.\-])-?\d+\.\d{1,2}(?![0-9])" +
        @"|\(\d{1,3}(?:,\d{3})+\.\d{1,2}\)",
        RegexOptions.Compiled);

    private static readonly Regex NoteTailRx = new(
        @"(?:^|\s)((?:[0-9]{1,3}|[一二三四五六七八九十]{1,3}[、.．][0-9]{1,3})(?:[（(][0-9A-Za-z]{1,4}[)）])?)\s*$",
        RegexOptions.Compiled);

    private static readonly Regex UnitRx = new(@"单位(?:均为|为)?[：:]?\s*(?:人民币)?\s*(百万元|万元|千元|元|亿元)", RegexOptions.Compiled);
    private static readonly Regex SpacesRx = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex ParenContentRx = new(@"[（(][^（()）]*[)）]", RegexOptions.Compiled);
    private static readonly Regex PrefixRx = new(
        @"^(?:[一二三四五六七八九十]+[、.．]|[（(][一二三四五六七八九十]+[)）]|\d+[、.．]|其中[：:]|加[：:]|减[：:]|包括[：:]|其他[：:])+",
        RegexOptions.Compiled);

    // 只在项目名明显被折断时把下一行接上（括号不配对单独判断，见 LooksIncomplete）。
    private static readonly string[] IncompleteSuffixes =
    [
        "的", "和", "与", "及", "或", "以", "其", "现", "流", "支", "位", "非", "、"
    ];

    // ------------------------------------------------------------------ 主流程

    public static FilingAnalysis Extract(PdfTextDocument doc, FilingSourceMeta meta)
    {
        if (doc.Pages.Count == 0)
            throw new InvalidOperationException("PDF 没有任何页面，无法解析。");

        var full = BuildSearchText(doc, doc.Pages.Count);
        var result = new FilingAnalysis
        {
            Source = meta,
            AnalyzedAt = DateTime.Now,
            PageCount = doc.PageCount
        };

        ReadIdentity(doc, meta, result);

        // 找到正文里的各张报表标题（避开目录页：取第一次出现的独立成行的标题）。
        var headingPages = new Dictionary<string, int>();
        foreach (var heading in StatementHeadings)
        {
            var pageIndex = FindHeadingPage(doc, heading);
            if (pageIndex >= 0)
                headingPages[heading] = pageIndex;
        }

        ReadAudit(full, result, doc, headingPages);

        var specs = new[]
        {
            BalanceSpec(), IncomeSpec(), CashFlowSpec()
        };

        foreach (var spec in specs)
        {
            if (!headingPages.TryGetValue(spec.Heading, out var startPage))
                continue;

            var nextHeadingPage = doc.Pages.Count - 1;
            var foundNext = false;
            foreach (var other in headingPages)
            {
                if (other.Value > startPage || (other.Value == startPage && other.Key != spec.Heading))
                {
                    nextHeadingPage = Math.Min(nextHeadingPage, other.Value);
                    foundNext = true;
                }
            }

            // 银行等特殊版式可能缺少"母公司××表"标题或标题带"(续)"：无论如何，单张表最多向后取 12 页。
            if (!foundNext || nextHeadingPage > startPage + 12)
                nextHeadingPage = Math.Min(doc.Pages.Count - 1, startPage + 12);

            var rows = CollectRows(doc, startPage, nextHeadingPage, spec.Heading, null, out var unitText, out var endPage);
            if (rows.Count == 0)
                continue;

            var factor = UnitFactor(unitText);
            var statement = new StatementData
            {
                Name = spec.Name,
                ShortName = spec.ShortName,
                StartPage = startPage + 1,
                EndPage = endPage + 1,
                Unit = unitText,
                Items = rows.Select(r => new StatementItem
                {
                    Label = r.Label,
                    Note = r.Note,
                    Current = r.Amounts.Count >= 1 ? r.Amounts[0] * factor : null,
                    Prior = r.Amounts.Count >= 2 ? r.Amounts[1] * factor : null
                }).ToList()
            };
            result.Statements.Add(statement);
            ApplyCanonical(result.Metrics, spec, rows, factor);
        }

        // 现金流量表补充资料（间接法）：取折旧摊销合计，用于"经营现金流 vs 折旧摊销"判断。
        ExtractSupplement(doc, result);

        // 主要会计数据和财务指标（摘要表）：EPS、扣非净利润、加权 ROE 等。
        ExtractKeySummary(doc, result);

        // 计算类兜底：报表没给出、但摘要或恒等式可得的数字。
        FillDerivedBase(result);

        ReadDisclosures(full, result);
        return result;
    }

    // ------------------------------------------------------------------ 文档身份、审计意见

    private static void ReadIdentity(PdfTextDocument doc, FilingSourceMeta meta, FilingAnalysis result)
    {
        // 只在前 12 页（封面 / 公司简介）里找身份字段，避免正文释义干扰。
        var headFlat = BuildSearchText(doc, Math.Min(12, doc.Pages.Count));
        var headLines = string.Join("\n", doc.Pages.Take(Math.Min(12, doc.Pages.Count)).SelectMany(p => p.Lines.Select(l => l.Text)));

        var code = MatchGroup(headFlat, @"(?:公司代码|股票代码|证券代码)[：:]?(\d{6})");
        var shortName = MatchGroup(headFlat, @"公司的中文简称([\u4e00-\u9fa5A-Za-z0-9]{2,8}?)(?:公司的外文名称|公司英文名称|英文名称)");
        if (string.IsNullOrEmpty(shortName))
            shortName = MatchGroup(headFlat, @"(?:股票简称|证券简称)([\u4e00-\u9fa5A-Za-z\*]{2,8}?)(?:股票代码|证券代码|代码)");
        if (string.IsNullOrEmpty(shortName))
            shortName = MatchGroup(headFlat, @"公司简称[：:]([\u4e00-\u9fa5A-Za-z0-9\*]{2,4})");
        var company = MatchGroup(headFlat, @"公司的中文名称([\u4e00-\u9fa5A-Za-z0-9（）()·]{4,40}?)(?:公司的中文简称|公司的外文名称|公司法定代表人)");
        if (string.IsNullOrEmpty(company))
            company = MatchGroup(headLines, @"([\u4e00-\u9fa5]{2,20}(?:股份有限公司|有限责任公司|有限公司))");
        if (string.IsNullOrEmpty(shortName))
            shortName = MatchGroup(headLines, @"证券简称[：:]\s*([\u4e00-\u9fa5A-Za-z\*]{2,8})\s*(?:\r?\n|$)");

        // 封面常见版式："公司简称：贵州茅台" 后紧跟公司全称。
        if (string.IsNullOrEmpty(shortName) && !string.IsNullOrEmpty(company))
            shortName = company.Replace("股份有限公司", string.Empty).Replace("有限公司", string.Empty);
        if (string.IsNullOrEmpty(company) && !string.IsNullOrEmpty(shortName))
            company = shortName;

        var year = MatchGroup(headFlat, @"(20\d{2})\s*年\s*(?:年度报告|半年度报告|第一季度报告|第三季度报告)");
        if (string.IsNullOrEmpty(year))
            year = MatchGroup(headFlat, @"(20\d{2})\s*年\s*年度报告");
        string reportType;
        if (headFlat.Contains("半年度报告"))
            reportType = "半年度报告";
        else if (headFlat.Contains("第一季度报告"))
            reportType = "第一季度报告";
        else if (headFlat.Contains("第三季度报告"))
            reportType = "第三季度报告";
        else
            reportType = "年度报告";

        var period = string.IsNullOrEmpty(year)
            ? string.Empty
            : reportType switch
            {
                "半年度报告" => $"{year} 年半年度",
                "第一季度报告" => $"{year} 年第一季度",
                "第三季度报告" => $"{year} 年第三季度",
                _ => $"{year} 年度"
            };
        var title = string.IsNullOrEmpty(year) ? reportType : $"{year} 年{reportType}";
        if (!string.IsNullOrEmpty(shortName))
            title = $"{shortName} {title}";

        result.StockCode = !string.IsNullOrWhiteSpace(meta.StockCode) ? meta.StockCode : code ?? string.Empty;
        result.StockName = !string.IsNullOrWhiteSpace(meta.StockName) ? meta.StockName : shortName ?? string.Empty;
        result.CompanyName = company ?? string.Empty;
        result.Period = period;
        result.ReportType = reportType;
        result.ReportTitle = title;
        result.Source.StockCode = result.StockCode;
        result.Source.StockName = result.StockName;
        if (string.IsNullOrWhiteSpace(result.Source.Title))
            result.Source.Title = title;
    }

    private static void ReadAudit(string full, FilingAnalysis result, PdfTextDocument doc, Dictionary<string, int> headingPages)
    {
        // 审计意见：按严格程度从重到轻匹配（"无法表示意见" 里也含"表示意见"等，注意先后）。
        string opinion;
        var auditRegion = BuildAuditRegion(full);
        if (auditRegion.Contains("无法表示意见"))
            opinion = "无法表示意见";
        else if (auditRegion.Contains("否定意见"))
            opinion = "否定意见";
        else if (auditRegion.Contains("保留意见") && !auditRegion.Contains("无保留意见"))
            opinion = "保留意见";
        else if (auditRegion.Contains("带强调事项段") || auditRegion.Contains("强调事项段") ||
                 auditRegion.Contains("持续经营重大不确定性") || auditRegion.Contains("与持续经营相关的重大不确定性"))
            opinion = "带强调事项段的无保留意见";
        else if (auditRegion.Contains("标准无保留意见"))
            opinion = "标准无保留意见";
        else if (auditRegion.Contains("无保留意见"))
            opinion = "无保留意见";
        else
            opinion = string.Empty;
        result.AuditOpinion = opinion;

        var auditor = MatchGroup(full, @"([\u4e00-\u9fa5]{2,18}会计师事务所(?:[（(](?:特殊普通合伙|普通合伙)[)）])?)");
        if (string.IsNullOrEmpty(auditor))
            auditor = MatchGroup(full, @"([\u4e00-\u9fa5]{2,18}会计师事务所)");
        result.Auditor = auditor ?? string.Empty;

        // 非年报（季报等）通常未经审计，不把董事会决议日期误当成审计报告日期。
        if (string.IsNullOrEmpty(opinion) && !auditRegion.Contains("审计报告", StringComparison.Ordinal))
            return;

        // 审计报告日期：只看"合并资产负债表"之前的审计报告页，取落款处最后一个日期（中文数字或阿拉伯数字）。
        string dateScope;
        if (headingPages.TryGetValue("合并资产负债表", out var statementPage) && statementPage > 0)
        {
            var fromPage = Math.Max(0, statementPage - 9);
            dateScope = BuildSearchText(doc, fromPage, statementPage - fromPage + 1);
            var cut = dateScope.LastIndexOf("合并资产负债表", StringComparison.Ordinal);
            if (cut > 0)
                dateScope = dateScope[..cut];
        }
        else
        {
            dateScope = full;
        }

        var chineseDate = Regex.Matches(dateScope,
            @"([二〇零○]{2}[一二三四五六七八九十]{2})年([一二三四五六七八九十]{1,2})月([一二三四五六七八九十]{1,3})日");
        if (chineseDate.Count > 0)
        {
            var m = chineseDate[^1];
            result.AuditDate = ConvertChineseDate(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
        }
        else
        {
            var arabic = Regex.Matches(dateScope, @"(20\d{2})年(\d{1,2})月(\d{1,2})日");
            if (arabic.Count > 0)
            {
                var m = arabic[^1];
                result.AuditDate = ConvertChineseDate(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
            }
        }
    }

    /// <summary>审计报告 / 重要提示附近的文本窗口，避免把正文里"保留意见"等讨论当成审计意见。</summary>
    private static string BuildAuditRegion(string full)
    {
        var builder = new StringBuilder();
        var idx = full.IndexOf("重要提示", StringComparison.Ordinal);
        if (idx >= 0)
            builder.Append(full.AsSpan(idx, Math.Min(3500, full.Length - idx)));
        // 审计报告正文：取第一个审计意见表述附近（通常在财务报表之前）。
        var auditIdx = full.IndexOf("审计报告", StringComparison.Ordinal);
        if (auditIdx >= 0)
            builder.Append(full.AsSpan(auditIdx, Math.Min(6000, full.Length - auditIdx)));
        var opinionIdx = full.IndexOf("审计意见", StringComparison.Ordinal);
        if (opinionIdx >= 0)
            builder.Append(full.AsSpan(opinionIdx, Math.Min(1500, full.Length - opinionIdx)));
        return builder.Length == 0 ? full : builder.ToString();
    }

    private static string ConvertChineseDate(string y, string m, string d)
    {
        int year;
        if (int.TryParse(y, out var arabicYear))
        {
            year = arabicYear;
        }
        else
        {
            // "二〇二六" 是逐位数字，不是 2+0+2+6，也不是 26。
            var map = new Dictionary<char, int>
            {
                ['零'] = 0, ['〇'] = 0, ['○'] = 0, ['一'] = 1, ['二'] = 2, ['三'] = 3, ['四'] = 4,
                ['五'] = 5, ['六'] = 6, ['七'] = 7, ['八'] = 8, ['九'] = 9
            };
            if (y.Length == 4 && y.All(map.ContainsKey))
                year = map[y[0]] * 1000 + map[y[1]] * 100 + map[y[2]] * 10 + map[y[3]];
            else
                year = ToArabic(y);
        }

        var month = ToArabic(m);
        var day = ToArabic(d);
        if (year <= 0 || month <= 0 || day <= 0)
            return string.Empty;
        return $"{year:0000}-{month:00}-{day:00}";
    }

    private static int ToArabic(string value)
    {
        if (int.TryParse(value, out var number))
            return number;
        var digits = new Dictionary<char, int>
        {
            ['零'] = 0, ['〇'] = 0, ['○'] = 0, ['一'] = 1, ['二'] = 2, ['三'] = 3, ['四'] = 4,
            ['五'] = 5, ['六'] = 6, ['七'] = 7, ['八'] = 8, ['九'] = 9
        };
        var total = 0;
        var current = 0;
        foreach (var ch in value)
        {
            if (ch == '十')
            {
                total += (current == 0 ? 1 : current) * 10;
                current = 0;
            }
            else if (digits.TryGetValue(ch, out var digit))
            {
                current = digit;
            }
        }

        return total + current;
    }

    // ------------------------------------------------------------------ 报表标题定位与表格行还原

    private static int FindHeadingPage(PdfTextDocument doc, string heading)
    {
        for (var i = 0; i < doc.Pages.Count; i++)
        {
            if (doc.Pages[i].Lines.Any(l => NormalizeHeading(l.Text) == heading))
                return i;
        }

        return -1;
    }

    private static string NormalizeHeading(string line) => line.Replace(" ", string.Empty).Replace("\u3000", string.Empty);

    /// <summary>
    /// 用于跨行/跨页短语检索的干净全文：去掉页眉（公司名 + 年度报告）、页脚（页码）、
    /// 单位/币种/签字行，再去掉全部空白。否则页脚数字会与正文数字粘连（如员工数 34,992 + 31）。
    /// </summary>
    private static string BuildSearchText(PdfTextDocument doc, int pageCount) => BuildSearchText(doc, 0, pageCount);

    private static string BuildSearchText(PdfTextDocument doc, int fromPage, int pageCount)
    {
        var builder = new StringBuilder();
        var end = Math.Min(fromPage + pageCount, doc.Pages.Count);
        for (var p = Math.Max(0, fromPage); p < end; p++)
        {
            var lines = doc.Pages[p].Lines;
            for (var li = 0; li < lines.Count; li++)
            {
                var flat = NormalizeHeading(lines[li].Text);
                if (flat.Length == 0)
                    continue;
                if (Regex.IsMatch(flat, @"^\d+\s*/\s*\d+$"))
                    continue;
                if (li <= 1 && (flat.Contains("年度报告") || flat.Contains("半年度报告") || flat.Contains("季度报告")))
                    continue;
                if (flat.Contains("公司负责人：") || flat.Contains("法定代表人：") || flat.Contains("主管会计工作负责人") ||
                    flat.Contains("会计机构负责人"))
                    continue;
                builder.Append(flat);
            }
        }

        return builder.ToString();
    }

    private static bool IsStatementHeading(string flat) => StatementHeadings.Contains(flat, StringComparer.Ordinal);

    /// <summary>单位文本 → 换算为“元”的倍率。</summary>
    private static double UnitFactor(string unit) => unit switch
    {
        "百万元" => 1_000_000,
        "万元" => 10_000,
        "千元" => 1_000,
        "亿元" => 100_000_000,
        _ => 1
    };

    private static List<ParsedRow> CollectRows(PdfTextDocument doc, int startPage, int endPage, string startHeading,
        Func<string, bool>? additionalStop, out string unitText, out int lastPage)
        => CollectRows(doc, startPage, endPage, startHeading, additionalStop, null, out unitText, out lastPage);

    private static List<ParsedRow> CollectRows(PdfTextDocument doc, int startPage, int endPage, string startHeading,
        Func<string, bool>? additionalStop, Func<string, string>? sanitize, out string unitText, out int lastPage)
    {
        unitText = "元";
        lastPage = startPage;
        var rows = new List<ParsedRow>();
        var pending = new List<string>();
        double pendingLastY = 0;
        var pendingPage = -1;
        var seenStartHeading = false;
        var seenTableHeader = false;
        endPage = Math.Clamp(endPage, startPage, doc.Pages.Count - 1);

        for (var pageIndex = startPage; pageIndex <= endPage; pageIndex++)
        {
            var page = doc.Pages[pageIndex];
            lastPage = pageIndex;
            var lines = page.Lines;
            for (var li = 0; li < lines.Count; li++)
            {
                var line = lines[li];
                var flat = NormalizeHeading(line.Text);
                if (flat.Length == 0)
                    continue;

                if (startHeading.Length > 0 && !seenStartHeading)
                {
                    if (flat == startHeading)
                        seenStartHeading = true;
                    continue;
                }

                if (seenStartHeading && IsStatementHeading(flat))
                    return rows;
                if (additionalStop is not null && additionalStop(flat))
                    return rows;

                if (line.Text.Contains("单位"))
                {
                    var unitMatch = UnitRx.Match(line.Text.Replace(" ", string.Empty));
                    if (unitMatch.Success)
                    {
                        unitText = unitMatch.Groups[1].Value;
                        continue;
                    }
                }

                if (IsNoiseLine(flat, line.Text, li, seenTableHeader))
                    continue;
                if (flat.Contains("项目") && (flat.Contains("附注") || flat.Contains("本期") || flat.Contains("期末")) &&
                    !MoneyRx.IsMatch(line.Text))
                {
                    seenTableHeader = true;
                    pending.Clear();
                    pendingPage = -1;
                    continue;
                }

                var workText = sanitize is null ? line.Text : sanitize(line.Text);
                var matches = MoneyRx.Matches(workText);
                if (matches.Count > 0)
                {
                    var amounts = new List<double>(matches.Count);
                    foreach (Match m in matches)
                        amounts.Add(ParseAmount(m.Value));

                    var remainder = SpacesRx.Replace(MoneyRx.Replace(workText, " "), " ").Trim();
                    var note = string.Empty;
                    var noteMatch = NoteTailRx.Match(remainder);
                    if (noteMatch.Success)
                    {
                        note = noteMatch.Groups[1].Value;
                        remainder = remainder[..noteMatch.Index].Trim();
                    }

                    var labelPart = remainder.Replace(" ", string.Empty);
                    string label;
                    if (labelPart.Length > 0)
                    {
                        // 本行自带项目名：不要把它和上一行没有金额的独立科目（如"衍生金融资产"）拼在一起。
                        label = labelPart;
                        pending.Clear();
                        pendingPage = -1;
                    }
                    else
                    {
                        var contiguous = pending.Count > 0 && pendingPage == page.Number &&
                                         pendingLastY - line.Y <= 30;
                        label = contiguous ? string.Concat(pending) : string.Empty;
                        pending.Clear();
                        pendingPage = -1;
                    }

                    // 跨行折断的项目名：数字行后面可能跟着项目名的后半段。
                    while (li + 1 < lines.Count)
                    {
                        var next = lines[li + 1];
                        var nextFlat = NormalizeHeading(next.Text);
                        if (nextFlat.Length == 0 || MoneyRx.IsMatch(next.Text) || IsNoiseLine(nextFlat, next.Text, li + 1, true))
                            break;
                        if (!IsContinuationFragment(nextFlat, next, line, label))
                            break;
                        label += nextFlat;
                        li++;
                    }

                    if (label.Length > 0 && !IsNoiseLine(label, label, 2, true))
                        rows.Add(new ParsedRow(label, note, amounts, page.Number));
                }
                else
                {
                    if (IsSectionHeader(flat))
                    {
                        pending.Clear();
                        pendingPage = -1;
                        continue;
                    }

                    // 普通无金额行：可能是被折断项目名的前半段，也可能只是金额为空的一行科目。
                    if (pending.Count > 0 &&
                        (pendingPage != page.Number || pendingLastY - line.Y > 30 || pending.Count >= 3 ||
                         string.Concat(pending).Length > 40))
                        pending.Clear();
                    pending.Add(flat);
                    pendingLastY = line.Y;
                    pendingPage = page.Number;
                }
            }

            // 跨页：最后一个没接到金额的标签不带到下一页，页面边界的切断行几乎不出现项目名跨页。
            pending.Clear();
            pendingPage = -1;
        }

        return rows;
    }

    private static bool IsNoiseLine(string flat, string raw, int lineIndex, bool seenTableHeader)
    {
        if (flat.Length == 0)
            return true;
        if (Regex.IsMatch(flat, @"^\d+/\d+$"))
            return true;
        if (Regex.IsMatch(flat, @"^第\d+页"))
            return true;
        if (lineIndex <= 1 && (flat.Contains("年度报告") || flat.Contains("半年度报告") || flat.Contains("季度报告")))
            return true;
        if (flat.StartsWith("编制单位") || flat.StartsWith("币种"))
            return true;
        if (flat.Contains("公司负责人：") || flat.Contains("法定代表人：") || flat.Contains("主管会计工作负责人") ||
            flat.Contains("会计机构负责人"))
            return true;
        if (flat.StartsWith("项目附注") || flat.StartsWith("项目本期") || flat.StartsWith("项目期末"))
            return true;
        if (flat.StartsWith("附注") && !seenTableHeader)
            return false;
        if (flat.StartsWith("未经审计") || flat == "审计报告" || flat == "财务报表")
            return true;
        return false;
    }

    private static bool IsSectionHeader(string flat)
    {
        if (flat.EndsWith("：") || flat.EndsWith(":"))
            return true;
        if (Regex.IsMatch(flat, @"^[一二三四五六七八九十]+、.+"))
            return true;
        // 纯中文小标题（如"流动资产"）不当作待拼接的项目名片段。
        if (flat is "流动资产" or "非流动资产" or "流动负债" or "非流动负债" or "所有者权益" or "股东权益")
            return true;
        return false;
    }

    private static bool IsContinuationFragment(string nextFlat, PdfLine next, PdfLine current, string labelSoFar)
    {
        if (nextFlat.Length == 0 || nextFlat.Length > 24)
            return false;
        if (nextFlat.StartsWith("其中") || nextFlat.StartsWith("加：") || nextFlat.StartsWith("减："))
            return false;
        if (nextFlat.EndsWith("：") || nextFlat.EndsWith(":") || nextFlat.EndsWith("。") || nextFlat.EndsWith("、"))
            return false;
        if (nextFlat.Any(char.IsAsciiDigit))
            return false;
        if (Regex.IsMatch(nextFlat, @"^[一二三四五六七八九十]+、") || Regex.IsMatch(nextFlat, @"^（[一二三四五六七八九十]+）"))
            return false;
        if (!LooksIncomplete(labelSoFar))
            return false;
        // 同一页且紧挨着数字行（折断行通常 7–20 点）。
        return current.Y - next.Y >= 0 && current.Y - next.Y <= 24;
    }

    private static bool LooksIncomplete(string label)
    {
        if (label.Length == 0)
            return false;
        var open = label.Count(c => c is '（' or '(');
        var close = label.Count(c => c is '）' or ')');
        if (open > close)
            return true;
        return IncompleteSuffixes.Any(s => label.EndsWith(s, StringComparison.Ordinal));
    }

    private static double ParseAmount(string text)
    {
        var value = text.Trim();
        var negative = value.StartsWith('-') || (value.StartsWith('(') && value.EndsWith(')'));
        value = value.Trim('(', ')', '-', '+').Replace(",", string.Empty).Trim();
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            return 0;
        return negative ? -number : number;
    }

    // ------------------------------------------------------------------ 报表别名与指标映射

    private static StatementSpec BalanceSpec() => new()
    {
        Heading = "合并资产负债表",
        Name = "合并资产负债表",
        ShortName = "资产负债表",
        Aliases = new Dictionary<string, string>
        {
            ["货币资金"] = "monetaryFunds",
            ["交易性金融资产"] = "tradingFinAssets",
            ["应收票据"] = "notesReceivable",
            ["应收账款"] = "accountsReceivable",
            ["应收款项融资"] = "receivablesFinancing",
            ["预付款项"] = "prepayments",
            ["预付账款"] = "prepayments",
            ["其他应收款"] = "otherReceivables",
            ["存货"] = "inventory",
            ["长期应收款"] = "longTermReceivables",
            ["流动资产合计"] = "currentAssets",
            ["非流动资产合计"] = "nonCurrentAssets",
            ["债权投资"] = "debtInvestments",
            ["其他债权投资"] = "otherDebtInvestments",
            ["其他权益工具投资"] = "otherEquityInvestments",
            ["其他非流动金融资产"] = "otherNonCurrentFinAssets",
            ["长期股权投资"] = "longTermEquityInvestments",
            ["投资性房地产"] = "investmentProperty",
            ["固定资产"] = "fixedAssets",
            ["在建工程"] = "constructionInProgress",
            ["工程物资"] = "projectMaterials",
            ["无形资产"] = "intangibleAssets",
            ["商誉"] = "goodwill",
            ["长期待摊费用"] = "longTermPrepaidExpenses",
            ["递延所得税资产"] = "deferredTaxAssets",
            ["资产总计"] = "totalAssets",
            ["短期借款"] = "shortTermBorrowing",
            ["应付票据"] = "notesPayable",
            ["应付账款"] = "accountsPayable",
            ["预收款项"] = "advanceReceipts",
            ["合同负债"] = "contractLiabilities",
            ["应付职工薪酬"] = "employeePayables",
            ["应交税费"] = "taxesPayable",
            ["其他应付款"] = "otherPayables",
            ["流动负债合计"] = "currentLiabilities",
            ["一年内到期的非流动负债"] = "nonCurrentLiabilitiesDueWithin1Y",
            ["其他流动负债"] = "otherCurrentLiabilities",
            ["长期借款"] = "longTermBorrowing",
            ["应付债券"] = "bondsPayable",
            ["租赁负债"] = "leaseLiabilities",
            ["长期应付款"] = "longTermPayables",
            ["递延所得税负债"] = "deferredTaxLiabilities",
            ["非流动负债合计"] = "nonCurrentLiabilities",
            ["负债合计"] = "totalLiabilities",
            ["股本"] = "shareCapital",
            ["实收资本"] = "shareCapital",
            ["资本公积"] = "capitalReserve",
            ["盈余公积"] = "surplusReserve",
            ["未分配利润"] = "undistributedProfit",
            ["归属于母公司所有者权益合计"] = "parentEquity",
            ["归属于母公司股东权益合计"] = "parentEquity",
            ["少数股东权益"] = "minorityEquity",
            ["所有者权益合计"] = "totalEquity",
            ["股东权益合计"] = "totalEquity"
        }
    };

    private static StatementSpec IncomeSpec() => new()
    {
        Heading = "合并利润表",
        Name = "合并利润表",
        ShortName = "利润表",
        Aliases = new Dictionary<string, string>
        {
            ["营业总收入"] = "totalOperatingRevenue",
            ["营业收入"] = "revenue",
            ["营业成本"] = "operatingCost",
            ["税金及附加"] = "taxesAndSurcharges",
            ["销售费用"] = "sellingExpenses",
            ["管理费用"] = "adminExpenses",
            ["研发费用"] = "rndExpenses",
            ["财务费用"] = "financeExpenses",
            ["其他收益"] = "otherIncome",
            ["投资收益"] = "investmentIncome",
            ["公允价值变动收益"] = "fairValueChange",
            ["信用减值损失"] = "creditImpairment",
            ["资产减值损失"] = "assetImpairment",
            ["资产处置收益"] = "assetDisposalIncome",
            ["营业利润"] = "operatingProfit",
            ["营业外收入"] = "nonOperatingIncome",
            ["营业外支出"] = "nonOperatingExpense",
            ["利润总额"] = "profitTotal",
            ["所得税费用"] = "incomeTax",
            ["净利润"] = "netProfit",
            ["归属于母公司股东的净利润"] = "attributableNetProfit",
            ["归属于母公司所有者的净利润"] = "attributableNetProfit",
            ["少数股东损益"] = "minorityProfit",
            ["基本每股收益"] = "basicEps"
        }
    };

    private static StatementSpec CashFlowSpec() => new()
    {
        Heading = "合并现金流量表",
        Name = "合并现金流量表",
        ShortName = "现金流量表",
        Aliases = new Dictionary<string, string>
        {
            ["销售商品、提供劳务收到的现金"] = "cashFromSales",
            ["收到的税费返还"] = "taxRefund",
            ["经营活动现金流入小计"] = "operatingInflow",
            ["购买商品、接受劳务支付的现金"] = "cashPaidForGoods",
            ["支付给职工以及为职工支付的现金"] = "cashPaidEmployees",
            ["支付给职工及为职工支付的现金"] = "cashPaidEmployees",
            ["支付的各项税费"] = "cashPaidTaxes",
            ["经营活动现金流出小计"] = "operatingOutflow",
            ["经营活动产生的现金流量净额"] = "netOperatingCashFlow",
            ["收回投资收到的现金"] = "cashFromInvestmentRecovery",
            ["取得投资收益收到的现金"] = "cashFromInvestmentIncome",
            ["处置固定资产、无形资产和其他长期资产收回的现金净额"] = "cashFromDisposalAssets",
            ["投资活动现金流入小计"] = "investingInflow",
            ["购建固定资产、无形资产和其他长期资产支付的现金"] = "capex",
            ["投资支付的现金"] = "cashPaidForInvestments",
            ["投资活动现金流出小计"] = "investingOutflow",
            ["投资活动产生的现金流量净额"] = "netInvestingCashFlow",
            ["吸收投资收到的现金"] = "cashFromCapitalRaising",
            ["取得借款收到的现金"] = "cashFromBorrowing",
            ["筹资活动现金流入小计"] = "financingInflow",
            ["偿还债务支付的现金"] = "cashForDebtRepayment",
            ["分配股利、利润或偿付利息支付的现金"] = "cashForDividendsOrInterest",
            ["筹资活动现金流出小计"] = "financingOutflow",
            ["筹资活动产生的现金流量净额"] = "netFinancingCashFlow",
            ["汇率变动对现金及现金等价物的影响"] = "fxEffect",
            ["现金及现金等价物净增加额"] = "netCashIncrease",
            ["期初现金及现金等价物余额"] = "beginCash",
            ["期末现金及现金等价物余额"] = "endCash"
        }
    };

    private static void ApplyCanonical(FilingKeyMetrics m, StatementSpec spec, List<ParsedRow> rows, double factor)
    {
        var matched = new Dictionary<string, ParsedRow>(StringComparer.Ordinal);
        var orderedAliases = spec.Aliases.OrderByDescending(p => p.Key.Length).ToList();
        foreach (var row in rows)
        {
            var norm = NormalizeLabel(row.Label);
            if (norm.Length == 0)
                continue;

            string? key = null;
            if (spec.Aliases.TryGetValue(norm, out var exact))
                key = exact;
            if (key is null)
            {
                foreach (var (alias, candidate) in orderedAliases)
                {
                    if (alias.Length >= 4 && norm.Contains(alias, StringComparison.Ordinal))
                    {
                        key = candidate;
                        break;
                    }
                }
            }

            if (key is null || matched.ContainsKey(key))
                continue;

            // 同一行的数字多于 2 个时仅取前两列（本期、上期）；个别报表无附注列时也一样。
            matched[key] = row;
        }

        foreach (var (key, row) in matched)
        {
            double? current = row.Amounts.Count >= 1 ? row.Amounts[0] * factor : null;
            double? prior = row.Amounts.Count >= 2 ? row.Amounts[1] * factor : null;
            Assign(m, key, current);
            AssignPrior(m, key, prior);
        }
    }

    private static void Assign(FilingKeyMetrics m, string key, double? value)
    {
        switch (key)
        {
            case "monetaryFunds": m.MonetaryFunds = value; break;
            case "tradingFinAssets": m.TradingFinAssets = value; break;
            case "notesReceivable": m.NotesReceivable = value; break;
            case "accountsReceivable": m.AccountsReceivable = value; break;
            case "receivablesFinancing": m.ReceivablesFinancing = value; break;
            case "prepayments": m.Prepayments = value; break;
            case "otherReceivables": m.OtherReceivables = value; break;
            case "inventory": m.Inventory = value; break;
            case "longTermReceivables": m.LongTermReceivables = value; break;
            case "currentAssets": m.CurrentAssets = value; break;
            case "nonCurrentAssets": m.NonCurrentAssets = value; break;
            case "debtInvestments": m.DebtInvestments = value; break;
            case "otherDebtInvestments": m.OtherDebtInvestments = value; break;
            case "otherEquityInvestments": m.OtherEquityInvestments = value; break;
            case "otherNonCurrentFinAssets": m.OtherNonCurrentFinAssets = value; break;
            case "longTermEquityInvestments": m.LongTermEquityInvestments = value; break;
            case "investmentProperty": m.InvestmentProperty = value; break;
            case "fixedAssets": m.FixedAssets = value; break;
            case "constructionInProgress": m.ConstructionInProgress = value; break;
            case "projectMaterials": m.ProjectMaterials = value; break;
            case "intangibleAssets": m.IntangibleAssets = value; break;
            case "goodwill": m.Goodwill = value; break;
            case "longTermPrepaidExpenses": m.LongTermPrepaidExpenses = value; break;
            case "deferredTaxAssets": m.DeferredTaxAssets = value; break;
            case "totalAssets": m.TotalAssets = value; break;
            case "shortTermBorrowing": m.ShortTermBorrowing = value; break;
            case "notesPayable": m.NotesPayable = value; break;
            case "accountsPayable": m.AccountsPayable = value; break;
            case "advanceReceipts": m.AdvanceReceipts = value; break;
            case "contractLiabilities": m.ContractLiabilities = value; break;
            case "employeePayables": m.EmployeePayables = value; break;
            case "taxesPayable": m.TaxesPayable = value; break;
            case "otherPayables": m.OtherPayables = value; break;
            case "currentLiabilities": m.CurrentLiabilities = value; break;
            case "nonCurrentLiabilitiesDueWithin1Y": m.NonCurrentLiabilitiesDueWithin1Y = value; break;
            case "otherCurrentLiabilities": m.OtherCurrentLiabilities = value; break;
            case "longTermBorrowing": m.LongTermBorrowing = value; break;
            case "bondsPayable": m.BondsPayable = value; break;
            case "leaseLiabilities": m.LeaseLiabilities = value; break;
            case "longTermPayables": m.LongTermPayables = value; break;
            case "deferredTaxLiabilities": m.DeferredTaxLiabilities = value; break;
            case "nonCurrentLiabilities": m.NonCurrentLiabilities = value; break;
            case "totalLiabilities": m.TotalLiabilities = value; break;
            case "shareCapital": m.ShareCapital = value; break;
            case "capitalReserve": m.CapitalReserve = value; break;
            case "surplusReserve": m.SurplusReserve = value; break;
            case "undistributedProfit": m.UndistributedProfit = value; break;
            case "parentEquity": m.ParentEquity = value; break;
            case "minorityEquity": m.MinorityEquity = value; break;
            case "totalEquity": m.TotalEquity = value; break;
            case "totalOperatingRevenue": m.TotalOperatingRevenue = value; break;
            case "revenue": m.Revenue = value; break;
            case "operatingCost": m.OperatingCost = value; break;
            case "taxesAndSurcharges": m.TaxesAndSurcharges = value; break;
            case "sellingExpenses": m.SellingExpenses = value; break;
            case "adminExpenses": m.AdminExpenses = value; break;
            case "rndExpenses": m.RndExpenses = value; break;
            case "financeExpenses": m.FinanceExpenses = value; break;
            case "otherIncome": m.OtherIncome = value; break;
            case "investmentIncome": m.InvestmentIncome = value; break;
            case "fairValueChange": m.FairValueChange = value; break;
            case "creditImpairment": m.CreditImpairment = value; break;
            case "assetImpairment": m.AssetImpairment = value; break;
            case "assetDisposalIncome": m.AssetDisposalIncome = value; break;
            case "operatingProfit": m.OperatingProfit = value; break;
            case "nonOperatingIncome": m.NonOperatingIncome = value; break;
            case "nonOperatingExpense": m.NonOperatingExpense = value; break;
            case "profitTotal": m.ProfitTotal = value; break;
            case "incomeTax": m.IncomeTax = value; break;
            case "netProfit": m.NetProfit = value; break;
            case "attributableNetProfit": m.AttributableNetProfit = value; break;
            case "minorityProfit": m.MinorityProfit = value; break;
            case "basicEps": m.BasicEps = value; break;
            case "cashFromSales": m.CashFromSales = value; break;
            case "cashPaidEmployees": m.CashPaidEmployees = value; break;
            case "netOperatingCashFlow": m.NetOperatingCashFlow = value; break;
            case "cashFromDisposalAssets": m.CashFromDisposalAssets = value; break;
            case "capex": m.Capex = value; break;
            case "netInvestingCashFlow": m.NetInvestingCashFlow = value; break;
            case "netFinancingCashFlow": m.NetFinancingCashFlow = value; break;
            case "cashForDividendsOrInterest": m.DividendsInterestPaid = value; break;
            case "netCashIncrease": m.NetCashIncrease = value; break;
            case "beginCash": m.BeginCash = value; break;
            case "endCash": m.EndCash = value; break;
        }
    }

    private static void AssignPrior(FilingKeyMetrics m, string key, double? value)
    {
        switch (key)
        {
            case "monetaryFunds": m.MonetaryFundsPrior = value; break;
            case "accountsReceivable": m.AccountsReceivablePrior = value; break;
            case "prepayments": m.PrepaymentsPrior = value; break;
            case "otherReceivables": m.OtherReceivablesPrior = value; break;
            case "inventory": m.InventoryPrior = value; break;
            case "currentAssets": m.CurrentAssetsPrior = value; break;
            case "fixedAssets": m.FixedAssetsPrior = value; break;
            case "constructionInProgress": m.ConstructionInProgressPrior = value; break;
            case "intangibleAssets": m.IntangibleAssetsPrior = value; break;
            case "goodwill": m.GoodwillPrior = value; break;
            case "longTermPrepaidExpenses": m.LongTermPrepaidExpensesPrior = value; break;
            case "deferredTaxAssets": m.DeferredTaxAssetsPrior = value; break;
            case "totalAssets": m.TotalAssetsPrior = value; break;
            case "notesPayable": m.NotesPayablePrior = value; break;
            case "accountsPayable": m.AccountsPayablePrior = value; break;
            case "contractLiabilities": m.ContractLiabilitiesPrior = value; break;
            case "employeePayables": m.EmployeePayablesPrior = value; break;
            case "currentLiabilities": m.CurrentLiabilitiesPrior = value; break;
            case "totalLiabilities": m.TotalLiabilitiesPrior = value; break;
            case "parentEquity": m.ParentEquityPrior = value; break;
            case "totalEquity": m.TotalEquityPrior = value; break;
            case "totalOperatingRevenue": m.TotalOperatingRevenuePrior = value; break;
            case "revenue": m.RevenuePrior = value; break;
            case "operatingCost": m.OperatingCostPrior = value; break;
            case "sellingExpenses": m.SellingExpensesPrior = value; break;
            case "adminExpenses": m.AdminExpensesPrior = value; break;
            case "financeExpenses": m.FinanceExpensesPrior = value; break;
            case "operatingProfit": m.OperatingProfitPrior = value; break;
            case "profitTotal": m.ProfitTotalPrior = value; break;
            case "netProfit": m.NetProfitPrior = value; break;
            case "attributableNetProfit": m.AttributableNetProfitPrior = value; break;
            case "basicEps": m.BasicEpsPrior = value; break;
            case "cashFromSales": m.CashFromSalesPrior = value; break;
            case "cashPaidEmployees": m.CashPaidEmployeesPrior = value; break;
            case "netOperatingCashFlow": m.NetOperatingCashFlowPrior = value; break;
            case "capex": m.CapexPrior = value; break;
            case "netInvestingCashFlow": m.NetInvestingCashFlowPrior = value; break;
            case "netFinancingCashFlow": m.NetFinancingCashFlowPrior = value; break;
            case "cashForDividendsOrInterest": m.DividendsInterestPaidPrior = value; break;
            case "netCashIncrease": m.NetCashIncreasePrior = value; break;
            case "endCash": m.EndCashPrior = value; break;
        }
    }

    private static string NormalizeLabel(string label)
    {
        var text = SpacesRx.Replace(label, string.Empty);
        // 去掉括号注释，如（亏损以“－”号填列）、(元/股)、（或股东权益）等；可能有多层。
        for (var i = 0; i < 3; i++)
        {
            var next = ParenContentRx.Replace(text, string.Empty);
            if (next == text)
                break;
            text = next;
        }

        text = PrefixRx.Replace(text, string.Empty);
        return text.Trim(' ', '：', ':', '、', '。', '．');
    }

    // ------------------------------------------------------------------ 现金流量表补充资料（折旧摊销）

    private static void ExtractSupplement(PdfTextDocument doc, FilingAnalysis result)
    {
        var start = -1;
        for (var i = 0; i < doc.Pages.Count; i++)
        {
            if (doc.Pages[i].FlatText.Contains("将净利润调节为经营活动现金流量", StringComparison.Ordinal) ||
                doc.Pages[i].FlatText.Contains("现金流量表补充资料", StringComparison.Ordinal))
            {
                start = i;
                break;
            }
        }

        if (start < 0)
            return;

        var end = Math.Min(doc.Pages.Count - 1, start + 3);
        var rows = CollectRows(doc, start, end, string.Empty, flat =>
            flat.Contains("现金及现金等价物净变动情况") || flat.Contains("不涉及现金收支"), out _, out _);
        if (rows.Count == 0)
            return;

        double? depCurrent = null, depPrior = null;
        var depSum = 0.0;
        var depPriorSum = 0.0;
        var hasDep = false;
        var hasDepPrior = false;
        const string depAliases =
            "固定资产折旧|油气资产折耗|生产性生物资产折旧|使用权资产摊销|无形资产摊销|长期待摊费用摊销|投资性房地产折旧";

        var depreciationRows = new List<StatementItem>();
        foreach (var row in rows)
        {
            var norm = NormalizeLabel(row.Label);
            if (!Regex.IsMatch(norm, depAliases))
                continue;

            depreciationRows.Add(new StatementItem
            {
                Label = row.Label,
                Note = row.Note,
                Current = row.Amounts.Count >= 1 ? row.Amounts[0] : null,
                Prior = row.Amounts.Count >= 2 ? row.Amounts[1] : null
            });
            if (row.Amounts.Count >= 1)
            {
                depSum += row.Amounts[0];
                hasDep = true;
            }

            if (row.Amounts.Count >= 2)
            {
                depPriorSum += row.Amounts[1];
                hasDepPrior = true;
            }

            if (norm.Contains("固定资产折旧"))
            {
                depCurrent = row.Amounts.Count >= 1 ? row.Amounts[0] : null;
                depPrior = row.Amounts.Count >= 2 ? row.Amounts[1] : null;
            }
        }

        if (hasDep)
            result.Metrics.DepreciationAmortization = depSum;
        if (hasDepPrior)
            result.Metrics.DepreciationAmortizationPrior = depPriorSum;

        if (depreciationRows.Count > 0)
        {
            result.Statements.Add(new StatementData
            {
                Name = "现金流量表补充资料（折旧与摊销）",
                ShortName = "补充资料",
                StartPage = start + 1,
                EndPage = end + 1,
                Unit = "元",
                Items = depreciationRows
            });
        }

        _ = depCurrent;
        _ = depPrior;
    }

    // ------------------------------------------------------------------ 主要会计数据和财务指标（摘要表）

    private static void ExtractKeySummary(PdfTextDocument doc, FilingAnalysis result)
    {
        var start = -1;
        for (var i = 0; i < doc.Pages.Count; i++)
        {
            var flat = doc.Pages[i].FlatText;
            // 跳过目录页：内容页同时有"主要会计数据和财务指标"与带两位小数的金额。
            if (flat.Contains("主要会计数据和财务指标", StringComparison.Ordinal) &&
                Regex.IsMatch(flat, @"\d[\d,]*\.\d{2}"))
            {
                start = i;
                break;
            }
        }

        if (start < 0)
            return;

        var end = Math.Min(doc.Pages.Count - 1, start + 4);
        var rows = CollectRows(doc, start, end, string.Empty, flat =>
            flat.StartsWith("第三节"),
            text => Regex.Replace(text, @"(?:减少|增加|下降|上升)\s*[\d.]+\s*个百分点", " "),
            out _, out _);

        foreach (var row in rows)
        {
            var norm = NormalizeLabel(row.Label);
            if (norm.Length == 0 || row.Amounts.Count == 0)
                continue;

            // 摘要表列：本期 / 上期 / 增减 / 上年同期（或前三年的第三列）。
            var current = row.Amounts[0];
            double? prior = row.Amounts.Count >= 2 ? row.Amounts[1] : null;

            switch (norm)
            {
                case "归属于上市公司股东的净利润":
                    result.Metrics.AttributableNetProfit ??= current;
                    result.Metrics.AttributableNetProfitPrior ??= prior;
                    break;
                case "归属于上市公司股东的扣除非经常性损益的净利润":
                case "扣除非经常性损益后的净利润":
                    result.Metrics.DeductedNetProfit ??= current;
                    result.Metrics.DeductedNetProfitPrior ??= prior;
                    break;
                case "基本每股收益":
                    result.Metrics.BasicEps ??= current;
                    result.Metrics.BasicEpsPrior ??= prior;
                    break;
                case "加权平均净资产收益率":
                    result.Metrics.WeightedRoe ??= current;
                    result.Metrics.WeightedRoePrior ??= prior;
                    break;
                case "经营活动产生的现金流量净额":
                    result.Metrics.NetOperatingCashFlow ??= current;
                    result.Metrics.NetOperatingCashFlowPrior ??= prior;
                    break;
                case "归属于上市公司股东的净资产":
                    result.Metrics.ParentEquity ??= current;
                    result.Metrics.ParentEquityPrior ??= prior;
                    break;
                case "总资产":
                    result.Metrics.TotalAssets ??= current;
                    result.Metrics.TotalAssetsPrior ??= prior;
                    break;
                case "股本":
                    result.Metrics.ShareCapital ??= current;
                    break;
            }
        }
    }

    private static void FillDerivedBase(FilingAnalysis result)
    {
        var m = result.Metrics;

        // 利润表若没有单列"营业总收入"（部分季报），用营业收入代替。
        if (m.TotalOperatingRevenue is null || m.TotalOperatingRevenue <= 0)
            m.TotalOperatingRevenue = m.Revenue;
        if (m.TotalOperatingRevenuePrior is null || m.TotalOperatingRevenuePrior <= 0)
            m.TotalOperatingRevenuePrior = m.RevenuePrior;

        // 利润总额可由 营业利润 + 营业外收入 − 营业外支出 还原（报表未单独抽到时）。
        if (m.ProfitTotal is null && m.OperatingProfit is not null)
            m.ProfitTotal = m.OperatingProfit + (m.NonOperatingIncome ?? 0) - (m.NonOperatingExpense ?? 0);

        // 归母净利润缺失时退回净利润；反之亦然。
        if (m.AttributableNetProfit is null && m.NetProfit is not null && (m.MinorityProfit ?? 0) == 0)
            m.AttributableNetProfit = m.NetProfit;
        if (m.NetProfit is null && m.AttributableNetProfit is not null)
            m.NetProfit = m.AttributableNetProfit + (m.MinorityProfit ?? 0);
        if (m.NetProfitPrior is null && m.AttributableNetProfitPrior is not null)
            m.NetProfitPrior = m.AttributableNetProfitPrior;
        if (m.AttributableNetProfitPrior is null && m.NetProfitPrior is not null && (m.MinorityProfit ?? 0) == 0)
            m.AttributableNetProfitPrior = m.NetProfitPrior;

        // 少数股东权益 / 合计净资产：用资产 − 负债 校验。
        if (m.TotalEquity is null && m.TotalAssets is not null && m.TotalLiabilities is not null)
            m.TotalEquity = m.TotalAssets - m.TotalLiabilities;
        if (m.TotalEquityPrior is null && m.TotalAssetsPrior is not null && m.TotalLiabilitiesPrior is not null)
            m.TotalEquityPrior = m.TotalAssetsPrior - m.TotalLiabilitiesPrior;

        // 分红率：报表未直接抽取到时，用 现金分红合计 ÷ 归母净利润 计算。
        if (m.DividendPayoutRatio is null && m.DividendTotal is not null && m.AttributableNetProfit is > 0)
            m.DividendPayoutRatio = Math.Round(m.DividendTotal.Value / m.AttributableNetProfit.Value * 100, 2);

        // 扣非差额（非经常性损益影响的归母利润）。
        if (m.DeductedNetProfit is not null && m.AttributableNetProfit is not null)
            m.NetProfitDeductedDiff = m.AttributableNetProfit - m.DeductedNetProfit;
    }

    // ------------------------------------------------------------------ 重要提示 / 董事会报告 / 分红

    private static void ReadDisclosures(string full, FilingAnalysis result)
    {
        var m = result.Metrics;

        // 重要提示里的三项"是/否"问答：紧跟在问句 "情况" 后面的答案。
        var fundOccupation = MatchYesNo(full, "非经营性占用资金情况");
        var irregularGuarantee = MatchYesNo(full, "对外提供担保的情况");
        var directorsCannotGuarantee = MatchYesNo(full,
            "无法保证公司所披露年度报告的真实性、准确性和完整性",
            "无法保证年度报告内容的真实性、准确性和完整性",
            "无法保证年度报告的真实性、准确性和完整性");

        result.Source.ReportType = result.ReportType;
        result.ImportantFlags.FundOccupation = fundOccupation;
        result.ImportantFlags.IrregularGuarantee = irregularGuarantee;
        result.ImportantFlags.DirectorsCannotGuarantee = directorsCannotGuarantee;

        // 分红：每 10 股派息、现金分红总额、分红率。
        m.DividendPer10 = ParseFirstNumber(full, @"每10股派息数（元）（含税）([\d,]+\.?\d*)");
        if (m.DividendPer10 is null)
        {
            var perShare = ParseFirstNumber(full, @"每股派发现金红利([\d,]+\.?\d*)元");
            if (perShare is not null)
                m.DividendPer10 = perShare * 10;
        }

        m.DividendTotal = ParseFirstNumber(full, @"合计拟派发现金红利([\d,]+\.\d+)元");
        if (m.DividendTotal is null)
            m.DividendTotal = ParseFirstNumber(full, @"现金分红金额（含税）([\d,]+\.\d+)");
        m.DividendPayoutRatio = ParseFirstNumber(full, @"合计分红金额占合并报表中归属于上市公司普通股股东的净利润的比率（%）([\d.]+)");
        if (m.DividendPayoutRatio is null)
            m.DividendPayoutRatio = ParseFirstNumber(full, @"现金分红金额占合并报表中归属于上市公司普通股股东的净利润的比率（%）([\d.]+)");

        // 董事会报告要点。
        m.RndTotal = ParseFirstNumber(full, @"研发投入合计([\d,]+\.\d+)");
        m.RndRevenueRatio = ParseFirstNumber(full, @"研发投入总额占营业收入比例（%）([\d.]+)");
        m.Top5CustomerRatio = ParseFirstNumber(full, @"前五名客户销售额.{0,60}?占年度销售总额([\d.]+)%");
        m.Employees = ParseFirstNumber(full, @"在职员工的数量合计([\d,]+)");
        if (m.Employees is null)
            m.Employees = ParseFirstNumber(full, @"员工总数([\d,]+)");

        AddNotes(full, result);
    }

    private static string MatchYesNo(string full, params string[] questionTails)
    {
        foreach (var tail in questionTails)
        {
            var found = MatchYesNo(full, tail, single: true);
            if (found.Length > 0)
                return found;
        }

        return string.Empty;
    }

    private static string MatchYesNo(string full, string questionTail, bool single)
    {
        _ = single;
        var idx = full.IndexOf(questionTail, StringComparison.Ordinal);
        if (idx < 0)
            return string.Empty;
        var after = idx + questionTail.Length;
        // 跳过可选字（如"是否"已在问句里），看紧随其后的“是/否”。
        var window = full.AsSpan(after, Math.Min(20, full.Length - after));
        foreach (var ch in window)
        {
            if (ch is '是' or '否')
                return ch.ToString();
            if (ch is '√' or '□' || ch == '适' || ch == '用' || ch == '不' || ch == '、' || ch == '，')
                continue;
            // 遇到下一个问题/章节就停止。
            if (ch > 0x4e00 && ch is not ('：' or ':'))
                break;
        }

        return string.Empty;
    }

    private static double? ParseFirstNumber(string text, string pattern)
    {
        var match = Regex.Match(text, pattern);
        if (!match.Success)
            return null;
        var raw = match.Groups[1].Value.Replace(",", string.Empty);
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private static void AddNotes(string full, FilingAnalysis result)
    {
        var m = result.Metrics;

        if (m.Top5CustomerRatio is not null)
        {
            result.ManagementNotes.Add(new FilingNote
            {
                Title = "前五名客户集中度",
                Text = $"前五名客户销售额占年度销售总额 {m.Top5CustomerRatio:0.00}%（董事会报告 · 主要销售客户情况）。"
            });
        }

        if (m.RndTotal is not null || m.RndRevenueRatio is not null)
        {
            var text = new StringBuilder();
            if (m.RndTotal is not null)
                text.Append($"研发投入合计 {m.RndTotal.Value / 1e8:0.00} 亿元");
            if (m.RndRevenueRatio is not null)
                text.Append(text.Length > 0 ? "，" : string.Empty).Append($"占营业收入 {m.RndRevenueRatio:0.00}%");
            text.Append("。书中提醒：研发费用庞大究竟是机会还是风险，需要真正理解行业与企业后才能判断。");
            result.ManagementNotes.Add(new FilingNote { Title = "研发投入", Text = text.ToString() });
        }

        if (m.Employees is not null)
        {
            var note = new StringBuilder($"在职员工 {m.Employees.Value:N0} 人");
            if (m.CashPaidEmployees is not null && m.EmployeePayables is not null && m.EmployeePayablesPrior is not null)
            {
                var totalPay = m.EmployeePayables.Value - m.EmployeePayablesPrior.Value + m.CashPaidEmployees.Value;
                if (totalPay > 0)
                    note.Append($"；按书中公式（期末应付职工薪酬 − 期初 + 支付给职工的现金）测算薪酬总额 {totalPay / 1e8:0.00} 亿元，人均约 {totalPay / m.Employees.Value / 1e4:0.00} 万元/年");
            }

            note.Append("。薪酬总额不等于员工到手工资，含单位承担的五险一金等。");
            result.ManagementNotes.Add(new FilingNote { Title = "员工与人均薪酬", Text = note.ToString() });
        }

        if (m.DividendPer10 is not null || m.DividendTotal is not null)
        {
            var text = new StringBuilder("本报告期利润分配预案：");
            if (m.DividendPer10 is not null)
                text.Append($"每 10 股派息 {m.DividendPer10:0.##} 元（含税）");
            if (m.DividendTotal is not null)
                text.Append($"{(text.Length > 0 ? "，" : string.Empty)}现金分红合计 {m.DividendTotal.Value / 1e8:0.00} 亿元");
            if (m.DividendPayoutRatio is not null)
                text.Append($"，占归母净利润 {m.DividendPayoutRatio:0.00}%");
            text.Append("。");
            // 书中提醒：看见大额分红多想一分钟——先大额分红再融资的"飞去来器"型公司不少；也可能只是回报股东。
            result.ManagementNotes.Add(new FilingNote { Title = "利润分配预案", Text = text.ToString() });
        }

        // 风险提示与经营计划摘录（董事会报告里最值得逐段读的两块）。
        var riskStart = FindContentStart(full, "可能面对的风险");
        if (riskStart >= 0)
        {
            var excerpt = Slice(full, riskStart, 260);
            if (excerpt.Length > 10)
                result.ManagementNotes.Add(new FilingNote { Title = "可能面对的风险（原文摘录）", Text = excerpt });
        }

        var planStart = FindContentStart(full, "经营计划");
        if (planStart >= 0)
        {
            var excerpt = Slice(full, planStart, 240);
            if (excerpt.Length > 10)
                result.ManagementNotes.Add(new FilingNote { Title = "经营计划（原文摘录）", Text = excerpt });
        }

        // 分红率兜底：现金分红合计 ÷ 归母净利润（部分版式比率行跨页折行，正则抓不到）。
        if (m.DividendPayoutRatio is null && m.DividendTotal is not null && m.AttributableNetProfit is > 0)
            m.DividendPayoutRatio = Math.Round(m.DividendTotal.Value / m.AttributableNetProfit.Value * 100, 2);
    }

    private static int FindContentStart(string full, string heading)
    {
        // 目录与"重大风险提示"里也会出现标题字样；只认后面紧跟"适用/不适用"勾选标记的正文小节。
        var from = 0;
        while (true)
        {
            var index = full.IndexOf(heading, from, StringComparison.Ordinal);
            if (index < 0)
                return -1;
            var after = index + heading.Length;
            var span = full.Substring(after, Math.Min(40, full.Length - after));
            if (!span.Contains("敬请", StringComparison.Ordinal) && !span.StartsWith("....", StringComparison.Ordinal))
            {
                foreach (var marker in new[] { "√适用□不适用", "□适用√不适用", "√不适用", "适用" })
                {
                    var pos = span.IndexOf(marker, StringComparison.Ordinal);
                    if (pos >= 0 && pos <= 12)
                        return after + pos + marker.Length;
                }
            }

            from = after;
        }
    }

    private static string Slice(string text, int start, int length)
    {
        if (start < 0 || start >= text.Length)
            return string.Empty;
        var count = Math.Min(length, text.Length - start);
        var slice = text.Substring(start, count);
        var cut = slice.LastIndexOfAny(['。', '；']);
        if (cut >= 30)
            slice = slice[..(cut + 1)];
        return slice.Trim();
    }

    private static string? MatchGroup(string text, string pattern)
    {
        var match = Regex.Match(text, pattern);
        return match.Success ? match.Groups[1].Value : null;
    }
}
