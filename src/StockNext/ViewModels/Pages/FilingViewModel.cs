using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StockNext.Data.Models;
using StockNext.Data.Serialization;
using StockNext.Data.Services;
using StockNext.Services;
using StockNext.Storage;
using StockNext.Storage.Models;
using StockNext.Storage.Sqlite;
using TKCode.Arc;

namespace StockNext.ViewModels.Pages;

public sealed class FilingHistoryRow
{
    public FilingHistoryRow(FilingRecord record) => Record = record;

    public FilingRecord Record { get; }
    public string Id => Record.Id;
    public string Title => Record.Title;
    public string Subtitle => $"{Record.Period} · {(Record.Source == "cninfo" ? "巨潮" : "本地")} · {Record.CreatedAt:MM-dd HH:mm}";
    public string VerdictText => string.IsNullOrWhiteSpace(Record.Verdict) ? $"{Record.Score} 分" : $"{Record.Verdict} · {Record.Score}";
    public BadgeTone Tone => VerdictToneOf(Record.Verdict);

    public static BadgeTone VerdictToneOf(string verdict) => verdict switch
    {
        "通过初筛" => BadgeTone.Success,
        "需警惕" => BadgeTone.Warning,
        "排除" => BadgeTone.Danger,
        _ => BadgeTone.Neutral
    };
}

public sealed class FilingCheckRow
{
    public FilingCheckRow(FilingCheck check) => Check = check;

    public FilingCheck Check { get; }
    public string Title => Check.Title;
    public string Category => Check.Category;
    public string Detail => Check.Detail;
    public string RefText => string.IsNullOrWhiteSpace(Check.BookRef) ? string.Empty : "书中依据：" + Check.BookRef;
    public bool HasRef => !string.IsNullOrWhiteSpace(Check.BookRef);
    public string StatusText => Check.Status switch
    {
        "exclude" => "排除",
        "warn" => "警示",
        "good" => "正面",
        _ => "信息"
    };
    public BadgeTone Tone => Check.Status switch
    {
        "exclude" => BadgeTone.Danger,
        "warn" => BadgeTone.Warning,
        "good" => BadgeTone.Success,
        _ => BadgeTone.Info
    };
}

public sealed class FilingNoteRow
{
    public FilingNoteRow(FilingNote note) => Note = note;
    public FilingNote Note { get; }
    public string Title => Note.Title;
    public string Text => Note.Text;
}

public sealed class CninfoRow
{
    public CninfoRow(CninfoAnnouncement announcement) => Announcement = announcement;

    public CninfoAnnouncement Announcement { get; }
    public string Title => Announcement.Title;
    public string DateText => Announcement.Date.ToString("yyyy-MM-dd");
    public string CategoryText => Announcement.CategoryName;
    public BadgeTone Tone => Announcement.CategoryName.StartsWith("年度报告", StringComparison.Ordinal) ? BadgeTone.Info : BadgeTone.Neutral;
}

/// <summary>
/// 财报研读：本地 PDF 或巨潮网下载 → 按《手把手教你读财报》提取三张表、审计意见、重要提示、
/// 主要指标与董事会报告要点 → 逐一排除/警示 → 结果整份 JSON 存 SQLite 并同步到报告中心。
/// </summary>
public partial class FilingViewModel : ObservableObject
{
    private readonly IFilingService _filings;
    private readonly ICninfoClient _cninfo;
    private readonly StockDatabase _database;
    private readonly ReportService _reports;
    private FilingAnalysis? _analysis;
    private bool _loaded;
    private bool _suppressHistorySelection;

    public FilingViewModel(IFilingService filings, ICninfoClient cninfo, StockDatabase database, ReportService reports)
    {
        _filings = filings;
        _cninfo = cninfo;
        _database = database;
        _reports = reports;
    }

    public ObservableCollection<CninfoRow> CninfoResults { get; } = [];
    public ObservableCollection<FilingHistoryRow> History { get; } = [];

    [ObservableProperty] private FilingHistoryRow? _selectedHistory;

    partial void OnSelectedHistoryChanged(FilingHistoryRow? value)
    {
        if (_suppressHistorySelection || value is null || IsBusy)
            return;
        _ = SelectHistoryAsync(value.Id);
    }
    public ObservableCollection<FilingCheckRow> Exclusions { get; } = [];
    public ObservableCollection<FilingCheckRow> Warnings { get; } = [];
    public ObservableCollection<FilingCheckRow> Goods { get; } = [];
    public ObservableCollection<FilingCheckRow> Infos { get; } = [];
    public ObservableCollection<FilingCheckRow> Quality { get; } = [];
    public ObservableCollection<FilingNoteRow> Notes { get; } = [];
    public ObservableCollection<DataGridRow> RatioRows { get; } = [];
    public ObservableCollection<DataGridRow> StatementRows { get; } = [];

    public IReadOnlyList<string> StatementTabs { get; } = ["资产负债表", "利润表", "现金流量表", "折旧摊销"];

    [ObservableProperty] private string _localPath = string.Empty;
    [ObservableProperty] private string _cninfoCode = "600519";
    [ObservableProperty] private string _statusText = "选择本地 PDF，或输入股票代码从巨潮资讯网下载年报开始研读。";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isQuerying;
    [ObservableProperty] private string _busyText = string.Empty;
    [ObservableProperty] private bool _hasAnalysis;
    [ObservableProperty] private string _activeTab = "conclusion";
    [ObservableProperty] private string _statementTab = "balance";
    [ObservableProperty] private bool _hasCninfoResults;
    [ObservableProperty] private bool _hasHistory;
    [ObservableProperty] private bool _hasExclusions;
    [ObservableProperty] private bool _hasWarnings;
    [ObservableProperty] private bool _hasGoods;
    [ObservableProperty] private bool _hasInfos;
    [ObservableProperty] private bool _hasQuality;
    [ObservableProperty] private bool _hasNotes;
    [ObservableProperty] private bool _hasPortrait;

    // 头部
    [ObservableProperty] private string _headerTitle = string.Empty;
    [ObservableProperty] private string _headerSubtitle = string.Empty;
    [ObservableProperty] private string _verdictText = string.Empty;
    [ObservableProperty] private string _verdictReason = string.Empty;
    [ObservableProperty] private string _sourceText = string.Empty;
    [ObservableProperty] private BadgeTone _verdictTone = BadgeTone.Neutral;
    [ObservableProperty] private string _scoreText = "—";
    [ObservableProperty] private string _auditSummary = string.Empty;
    [ObservableProperty] private string _flagsSummary = string.Empty;
    [ObservableProperty] private string _portraitTitle = string.Empty;
    [ObservableProperty] private string _portraitText = string.Empty;
    [ObservableProperty] private string _markdownText = string.Empty;
    [ObservableProperty] private string _statementInfoText = string.Empty;

    // KPI 卡片
    [ObservableProperty] private double _revenueValue;
    [ObservableProperty] private string _revenueContext = "营业收入";
    [ObservableProperty] private double _netProfitValue;
    [ObservableProperty] private string _netProfitContext = "归母净利润";
    [ObservableProperty] private double _grossMarginValue;
    [ObservableProperty] private string _grossMarginContext = "毛利率";
    [ObservableProperty] private double _cashFlowValue;
    [ObservableProperty] private string _cashFlowContext = "经营现金流净额";

    public bool IsConclusionTab => ActiveTab == "conclusion";
    public bool IsMetricsTab => ActiveTab == "metrics";
    public bool IsStatementsTab => ActiveTab == "statements";
    public bool IsReportTab => ActiveTab == "report";

    partial void OnActiveTabChanged(string value)
    {
        OnPropertyChanged(nameof(IsConclusionTab));
        OnPropertyChanged(nameof(IsMetricsTab));
        OnPropertyChanged(nameof(IsStatementsTab));
        OnPropertyChanged(nameof(IsReportTab));
        if (value == "statements")
            UpdateStatementRows();
    }

    partial void OnStatementTabChanged(string value) => UpdateStatementRows();

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        if (_loaded)
            return;
        _loaded = true;
        await LoadHistoryAsync(ct).ConfigureAwait(true);
    }

    /// <summary>由视图的「选择 PDF」文件对话框调用。</summary>
    public void SetLocalFile(string path)
    {
        LocalPath = path;
        StatusText = $"已选择本地财报：{Path.GetFileName(path)}，点击「解析这份财报」开始。";
    }

    // ------------------------------------------------------------------ 命令

    [RelayCommand]
    private async Task AnalyzeLocalAsync()
    {
        if (IsBusy)
            return;
        var path = LocalPath?.Trim().Trim('"') ?? string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            StatusText = "请先选择或填写本地 PDF 财报路径。";
            return;
        }

        await RunAsync("正在读取 PDF 并按《手把手教你读财报》提取…",
            () => _filings.AnalyzeAsync(path, new FilingSourceMeta { Source = "local" })).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task QueryCninfoAsync()
    {
        if (IsQuerying || IsBusy)
            return;

        var code = NormalizeCode(CninfoCode);
        if (code.Length != 6)
        {
            StatusText = "请输入 6 位 A 股代码，例如 600519。";
            return;
        }

        try
        {
            IsQuerying = true;
            StatusText = $"正在查询巨潮资讯网 · {code} 的定期报告…";
            var list = await _cninfo.ListReportsAsync(code).ConfigureAwait(true);
            CninfoResults.Clear();
            foreach (var item in list)
                CninfoResults.Add(new CninfoRow(item));
            HasCninfoResults = CninfoResults.Count > 0;
            StatusText = CninfoResults.Count > 0
                ? $"巨潮资讯网找到 {CninfoResults.Count} 份定期报告，选择一份「下载并解析」。"
                : $"巨潮资讯网未找到 {code} 的定期报告（2015 年以来）。";
        }
        catch (Exception ex)
        {
            StatusText = $"巨潮查询失败：{ex.Message}";
            AppLog.Write("cninfo query failed " + ex);
        }
        finally
        {
            IsQuerying = false;
        }
    }

    [RelayCommand]
    private async Task DownloadAnnouncementAsync(CninfoRow? row)
    {
        if (row is null || IsBusy)
            return;
        var ann = row.Announcement;
        var code = string.IsNullOrWhiteSpace(ann.StockCode) ? NormalizeCode(CninfoCode) : ann.StockCode;
        await RunAsync($"正在从巨潮资讯网下载：{ann.Title}…", async () =>
        {
            var local = await _cninfo.DownloadAsync(ann, code, ann.StockName).ConfigureAwait(true);
            LocalPath = local;
            return await _filings.AnalyzeAsync(local, new FilingSourceMeta
            {
                Source = "cninfo",
                SourceUrl = "https://static.cninfo.com.cn/" + ann.AdjunctUrl.TrimStart('/'),
                StockCode = code,
                StockName = ann.StockName,
                Title = ann.Title,
                ReportType = BaseReportType(ann.CategoryName),
                LocalPath = local
            }).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task SelectHistoryAsync(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || IsBusy)
            return;
        try
        {
            IsBusy = true;
            BusyText = "正在读取已保存的财报分析…";
            var record = await _database.GetFilingAsync(id).ConfigureAwait(true);
            if (record is null)
            {
                StatusText = "该记录已不存在。";
                return;
            }

            var analysis = JsonSerializer.Deserialize(record.AnalysisJson, StockJsonContext.Default.FilingAnalysis);
            if (analysis is null)
            {
                StatusText = "保存的分析数据无法解析。";
                return;
            }

            if (string.IsNullOrWhiteSpace(analysis.Markdown))
                analysis.Markdown = ReportBuilder.FilingReport(analysis).Markdown;
            _currentRecordId = record.Id;
            Apply(analysis);
            MarkSelected(id);
            StatusText = $"已载入历史分析：{record.Title} · {record.CreatedAt:yyyy-MM-dd HH:mm}";
        }
        catch (Exception ex)
        {
            StatusText = $"读取失败：{ex.Message}";
            AppLog.Write("filing history load failed " + ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteHistoryAsync(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;
        try
        {
            await _database.DeleteFilingAsync(id).ConfigureAwait(true);
            if (_currentRecordId == id)
            {
                HasAnalysis = false;
                _analysis = null;
                _currentRecordId = null;
            }

            await LoadHistoryAsync().ConfigureAwait(true);
            StatusText = "已删除这条财报记录（导出的报告仍在报告中心）。";
        }
        catch (Exception ex)
        {
            StatusText = $"删除失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private void OpenFolder()
    {
        try
        {
            StoragePaths.Ensure();
            Process.Start(new ProcessStartInfo { FileName = StoragePaths.Filings, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText = $"打开目录失败：{ex.Message}";
        }
    }

    private string? _currentRecordId;

    private async Task RunAsync(string busyText, Func<Task<FilingAnalysis>> action)
    {
        try
        {
            IsBusy = true;
            BusyText = busyText;
            StatusText = busyText;
            var analysis = await action().ConfigureAwait(true);

            var record = new FilingRecord
            {
                StockCode = analysis.StockCode,
                StockName = analysis.StockName,
                CompanyName = analysis.CompanyName,
                Title = string.IsNullOrWhiteSpace(analysis.ReportTitle) ? "财报" : analysis.ReportTitle,
                ReportType = analysis.ReportType,
                Period = analysis.Period,
                Source = analysis.Source.Source,
                SourceUrl = analysis.Source.SourceUrl,
                LocalPath = analysis.Source.LocalPath,
                FileHash = analysis.Source.FileHash,
                PageCount = analysis.PageCount,
                Verdict = analysis.Verdict,
                Score = analysis.Score,
                Summary = analysis.Summary,
                AnalysisJson = JsonSerializer.Serialize(analysis, StockJsonContext.Default.FilingAnalysis),
                CreatedAt = DateTime.Now
            };
            await _database.AddFilingAsync(record).ConfigureAwait(true);
            _currentRecordId = record.Id;

            try
            {
                await _reports.SaveFilingAsync(analysis).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                // 报告中心写入失败不影响财报结果本身。
                AppLog.Write("filing report save failed " + ex);
            }

            Apply(analysis);
            await LoadHistoryAsync().ConfigureAwait(true);
            MarkSelected(record.Id);
            StatusText = $"解析完成并已保存到数据库：{analysis.Summary}";
        }
        catch (Exception ex)
        {
            StatusText = $"解析失败：{ex.Message}";
            AppLog.Write("filing analyze failed " + ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadHistoryAsync(CancellationToken ct = default)
    {
        _suppressHistorySelection = true;
        try
        {
            History.Clear();
            foreach (var record in await _database.ListFilingsAsync(ct).ConfigureAwait(true))
                History.Add(new FilingHistoryRow(record));
            HasHistory = History.Count > 0;
            SelectedHistory = _currentRecordId is null
                ? null
                : History.FirstOrDefault(row => row.Id == _currentRecordId);
        }
        finally
        {
            _suppressHistorySelection = false;
        }
    }

    private void MarkSelected(string id)
    {
        _suppressHistorySelection = true;
        try
        {
            SelectedHistory = History.FirstOrDefault(row => row.Id == id);
        }
        finally
        {
            _suppressHistorySelection = false;
        }
    }

    // ------------------------------------------------------------------ 应用结果

    private void Apply(FilingAnalysis a)
    {
        _analysis = a;
        HasAnalysis = true;
        ActiveTab = "conclusion";

        HeaderTitle = $"{a.StockName} · {(string.IsNullOrWhiteSpace(a.Period) ? a.ReportTitle : a.Period + " " + a.ReportType)}".Trim();
        HeaderSubtitle = $"{(string.IsNullOrWhiteSpace(a.CompanyName) ? "公司名称未识别" : a.CompanyName)} · 代码 {(string.IsNullOrWhiteSpace(a.StockCode) ? "—" : a.StockCode)} · {a.PageCount} 页 · 解析于 {a.AnalyzedAt:yyyy-MM-dd HH:mm}";
        VerdictText = a.Verdict;
        VerdictTone = FilingHistoryRow.VerdictToneOf(a.Verdict);
        ScoreText = $"{a.Score} 分";
        VerdictReason = a.VerdictReason;
        SourceText = a.Source.Source == "cninfo" ? "巨潮资讯网" : "本地 PDF";
        AuditSummary = $"审计意见：{(string.IsNullOrWhiteSpace(a.AuditOpinion) ? "未识别" : a.AuditOpinion)} · 会计师事务所：{(string.IsNullOrWhiteSpace(a.Auditor) ? "未识别" : a.Auditor)}" +
                       (string.IsNullOrWhiteSpace(a.AuditDate) ? string.Empty : $" · {a.AuditDate}");
        var f = a.ImportantFlags;
        FlagsSummary = $"重要提示 — 资金占用：{ShowFlag(f.FundOccupation)} · 违规担保：{ShowFlag(f.IrregularGuarantee)} · 半数以上董事无法保证：{ShowFlag(f.DirectorsCannotGuarantee)}";

        FillKpis(a);
        FillCollections(a);
        FillRatios(a);
        UpdateStatementRows();
        MarkdownText = a.Markdown;
    }

    private void FillKpis(FilingAnalysis a)
    {
        var m = a.Metrics;
        RevenueValue = Math.Round((m.Revenue ?? 0) / 1e8, 2);
        RevenueContext = m.Revenue is null ? "营业收入 · 未识别" : $"营业收入 · 同比 {SignedPercent(m.Revenue, m.RevenuePrior)}";
        NetProfitValue = Math.Round(((m.AttributableNetProfit ?? m.NetProfit) ?? 0) / 1e8, 2);
        NetProfitContext = m.AttributableNetProfit is null ? "归母净利润 · 未识别" : $"归母净利润 · 同比 {SignedPercent(m.AttributableNetProfit, m.AttributableNetProfitPrior)}";
        double? gross = m.Revenue is > 0 && m.OperatingCost is not null ? (m.Revenue - m.OperatingCost) / m.Revenue * 100 : null;
        GrossMarginValue = Math.Round(gross ?? 0, 2);
        GrossMarginContext = gross is null ? "毛利率 · 未识别" : "毛利率 =（营收 − 营业成本）÷ 营收";
        CashFlowValue = Math.Round((m.NetOperatingCashFlow ?? 0) / 1e8, 2);
        CashFlowContext = m.NetOperatingCashFlow is null ? "经营现金流净额 · 未识别" : $"经营现金流净额 · 同比 {SignedPercent(m.NetOperatingCashFlow, m.NetOperatingCashFlowPrior)}";
    }

    private void FillCollections(FilingAnalysis a)
    {
        Exclusions.Clear();
        Warnings.Clear();
        Goods.Clear();
        Infos.Clear();
        foreach (var check in a.Checks)
        {
            var row = new FilingCheckRow(check);
            switch (check.Status)
            {
                case "exclude": Exclusions.Add(row); break;
                case "warn": Warnings.Add(row); break;
                case "good": Goods.Add(row); break;
                default: Infos.Add(row); break;
            }
        }

        Quality.Clear();
        foreach (var item in a.QualityConditions)
            Quality.Add(new FilingCheckRow(item));

        Notes.Clear();
        foreach (var note in a.ManagementNotes)
            Notes.Add(new FilingNoteRow(note));

        HasExclusions = Exclusions.Count > 0;
        HasWarnings = Warnings.Count > 0;
        HasGoods = Goods.Count > 0;
        HasInfos = Infos.Count > 0;
        HasQuality = Quality.Count > 0;
        HasNotes = Notes.Count > 0;
        HasPortrait = a.Portrait is not null;
        if (a.Portrait is not null)
        {
            PortraitTitle = $"现金流肖像 {a.Portrait.Code} · {a.Portrait.Name}";
            PortraitText = a.Portrait.Description + a.Portrait.Assessment;
        }
        else
        {
            PortraitTitle = string.Empty;
            PortraitText = string.Empty;
        }
    }

    private void FillRatios(FilingAnalysis a)
    {
        RatioRows.Clear();
        foreach (var r in a.Ratios)
        {
            RatioRows.Add(new DataGridRow($"{r.Group}|{r.Name}")
            {
                { "group", r.Group },
                { "name", r.Name },
                { "value", r.Value },
                { "formula", r.Formula },
                { "assessment", r.Assessment }
            });
        }
    }

    private void UpdateStatementRows()
    {
        StatementRows.Clear();
        if (_analysis is null)
        {
            StatementInfoText = string.Empty;
            return;
        }

        var name = StatementTab switch
        {
            "income" => "合并利润表",
            "cash" => "合并现金流量表",
            "supplement" => "现金流量表补充资料（折旧与摊销）",
            _ => "合并资产负债表"
        };
        var statement = _analysis.Statements.FirstOrDefault(s => s.Name == name);
        if (statement is null)
        {
            StatementInfoText = $"这份 PDF 中未识别到「{name}」。";
            return;
        }

        StatementInfoText = $"{statement.Name} · PDF 第 {statement.StartPage}–{statement.EndPage} 页 · 原表单位：{statement.Unit} · 共提取 {statement.Items.Count} 行（金额统一折算为亿元）";
        foreach (var item in statement.Items)
        {
            StatementRows.Add(new DataGridRow(item.Label)
            {
                { "label", item.Label },
                { "note", item.Note },
                { "current", FormatYi(item.Current, withUnit: true) },
                { "prior", FormatYi(item.Prior, withUnit: true) }
            });
        }
    }

    private static string FormatYi(double? value, bool withUnit)
    {
        if (value is null)
            return "—";
        var text = (value.Value / 1e8).ToString("N2", CultureInfo.InvariantCulture);
        return withUnit ? text + " 亿" : text;
    }

    private static string SignedPercent(double? current, double? prior)
    {
        if (current is null || prior is null || prior == 0)
            return "—";
        var pct = (current.Value / prior.Value - 1) * 100;
        return $"{(pct >= 0 ? "+" : string.Empty)}{pct:0.00}%";
    }

    private static string ShowFlag(string value) => string.IsNullOrEmpty(value) ? "未识别" : value;

    private static string NormalizeCode(string? text)
    {
        var digits = new string((text ?? string.Empty).Where(char.IsDigit).ToArray());
        return digits.Length > 6 ? digits[..6] : digits;
    }

    private static string BaseReportType(string categoryName) => categoryName switch
    {
        var s when s.StartsWith("年度报告", StringComparison.Ordinal) => "年度报告",
        var s when s.StartsWith("半年度报告", StringComparison.Ordinal) => "半年度报告",
        var s when s.StartsWith("第一季度报告", StringComparison.Ordinal) => "第一季度报告",
        var s when s.StartsWith("第三季度报告", StringComparison.Ordinal) => "第三季度报告",
        _ => "定期报告"
    };
}
