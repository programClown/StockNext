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
    private readonly IStockDataService _data;
    private FilingAnalysis? _analysis;
    private bool _loaded;
    private bool _suppressHistorySelection;
    private bool _yoyAutoStarted;
    private int _yoyVersion;
    private string _lastFilingTab = "conclusion";

    public FilingViewModel(IFilingService filings, ICninfoClient cninfo, StockDatabase database,
        ReportService reports, IStockDataService data)
    {
        _filings = filings;
        _cninfo = cninfo;
        _database = database;
        _reports = reports;
        _data = data;
    }

    public ObservableCollection<CninfoRow> CninfoResults { get; } = [];
    public ObservableCollection<FilingHistoryRow> History { get; } = [];
    public ObservableCollection<FilingHistoryRow> FilteredHistory { get; } = [];

    [ObservableProperty] private FilingHistoryRow? _selectedHistory;
    [ObservableProperty] private bool _isHistoryDrawerOpen;
    [ObservableProperty] private string _historyRatingFilter = "all";
    [ObservableProperty] private bool _hasFilteredHistory;
    [ObservableProperty] private string _historyCountText = "暂无记录";

    partial void OnHistoryRatingFilterChanged(string value) => RebuildFilteredHistory();

    private void RebuildFilteredHistory()
    {
        FilteredHistory.Clear();
        var filter = HistoryRatingFilter;
        foreach (var row in History)
        {
            if (filter == "all" || string.Equals(row.Record.Verdict, filter, StringComparison.Ordinal))
                FilteredHistory.Add(row);
        }

        HasFilteredHistory = FilteredHistory.Count > 0;
        HistoryCountText = History.Count == 0 ? "暂无记录" : $"共 {History.Count} 份";
    }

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
    public ObservableCollection<DataGridRow> YoySizeRows { get; } = [];
    public ObservableCollection<DataGridRow> YoyBalanceRows { get; } = [];
    public ObservableCollection<DataGridRow> YoyQualityRows { get; } = [];

    public IReadOnlyList<string> StatementTabs { get; } = ["资产负债表", "利润表", "现金流量表", "折旧摊销"];

    [ObservableProperty] private string _localPath = string.Empty;
    [ObservableProperty] private string _cninfoCode = "600519";
    [ObservableProperty] private string _statusText = "选择本地 PDF 或从巨潮资讯网下载年报。";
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

    // 近 N 年环比
    [ObservableProperty] private string _yoyCode = "600519";
    [ObservableProperty] private string _yoyYearsText = "5";
    [ObservableProperty] private bool _isYoyBusy;
    [ObservableProperty] private bool _hasYoy;
    [ObservableProperty] private string _yoyHeadline = string.Empty;
    [ObservableProperty] private string _yoyRangeText = string.Empty;
    [ObservableProperty] private string _yoySourceText = string.Empty;
    [ObservableProperty] private string _yoyVerdictText = string.Empty;
    [ObservableProperty] private BadgeTone _yoyVerdictTone = BadgeTone.Info;
    [ObservableProperty] private string _yoySummary = string.Empty;
    [ObservableProperty] private string _yoyStatusText = "输入代码与近 N 年（1–10），点击「计算 N 年环比」。";
    [ObservableProperty] private string _yoyRevenueCagrText = "—";
    [ObservableProperty] private string _yoyRevenueContext = string.Empty;
    [ObservableProperty] private string _yoyProfitCagrText = "—";
    [ObservableProperty] private string _yoyProfitContext = string.Empty;
    [ObservableProperty] private string _yoyOcfCagrText = "—";
    [ObservableProperty] private string _yoyOcfContext = string.Empty;

    // 环比图表（按年度从早到晚）
    [ObservableProperty] private IReadOnlyList<ChartPoint> _yoyCategoryPoints = [];
    [ObservableProperty] private IReadOnlyList<ChartPoint> _yoyGrowthCategoryPoints = [];
    [ObservableProperty] private IReadOnlyList<double> _yoyRevenueValues = [];
    [ObservableProperty] private IReadOnlyList<double> _yoyProfitValues = [];
    [ObservableProperty] private IReadOnlyList<double> _yoyOcfValues = [];
    [ObservableProperty] private IReadOnlyList<double> _yoyRevenueYoyValues = [];
    [ObservableProperty] private IReadOnlyList<double> _yoyProfitYoyValues = [];
    [ObservableProperty] private IReadOnlyList<double> _yoyGrossValues = [];
    [ObservableProperty] private IReadOnlyList<double> _yoyNetMarginValues = [];
    [ObservableProperty] private IReadOnlyList<double> _yoyRoeValues = [];
    [ObservableProperty] private bool _hasYoyTrendChart;
    [ObservableProperty] private bool _hasYoyGrowthChart;
    [ObservableProperty] private bool _hasYoyMarginChart;
    [ObservableProperty] private bool _hasYoyCashChart;
    [ObservableProperty] private bool _isYoyDetailOpen;

    public bool IsConclusionTab => HasAnalysis && ActiveTab == "conclusion";
    public bool IsMetricsTab => HasAnalysis && ActiveTab == "metrics";
    public bool IsStatementsTab => HasAnalysis && ActiveTab == "statements";
    public bool IsYoyTab => ActiveTab == "yoy";
    public bool IsReportTab => HasAnalysis && ActiveTab == "report";
    public bool ShowFilingEmpty => !HasAnalysis && !IsYoyTab;
    public bool ShowAnalysisChrome => HasAnalysis && !IsYoyTab;

    /// <summary>左侧功能导航：单财报研读 / 近 N 年环比，切换右面板内容。</summary>
    public bool IsFilingNavSelected => !IsYoyTab;
    public bool IsYoyNavSelected => IsYoyTab;

    partial void OnHasAnalysisChanged(bool value)
    {
        OnPropertyChanged(nameof(IsConclusionTab));
        OnPropertyChanged(nameof(IsMetricsTab));
        OnPropertyChanged(nameof(IsStatementsTab));
        OnPropertyChanged(nameof(IsReportTab));
        OnPropertyChanged(nameof(ShowFilingEmpty));
        OnPropertyChanged(nameof(ShowAnalysisChrome));
        OnPropertyChanged(nameof(IsFilingNavSelected));
    }

    partial void OnActiveTabChanged(string value)
    {
        if (value is "conclusion" or "metrics" or "statements" or "report")
            _lastFilingTab = value;
        OnPropertyChanged(nameof(IsConclusionTab));
        OnPropertyChanged(nameof(IsMetricsTab));
        OnPropertyChanged(nameof(IsStatementsTab));
        OnPropertyChanged(nameof(IsYoyTab));
        OnPropertyChanged(nameof(IsReportTab));
        OnPropertyChanged(nameof(ShowFilingEmpty));
        OnPropertyChanged(nameof(ShowAnalysisChrome));
        OnPropertyChanged(nameof(IsFilingNavSelected));
        OnPropertyChanged(nameof(IsYoyNavSelected));
        if (value == "statements")
            UpdateStatementRows();
        if (value == "yoy" && !HasYoy && !IsYoyBusy && !_yoyAutoStarted)
        {
            _yoyAutoStarted = true;
            _ = AnalyzeYoyAsync();
        }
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
            if (CninfoResults.Count > 0)
                ToastService.Success("巨潮查询完成", $"找到 {CninfoResults.Count} 份定期报告");
            else
                ToastService.Info("巨潮查询完成", $"未找到 {code} 的定期报告");
        }
        catch (Exception ex)
        {
            StatusText = $"巨潮查询失败：{ex.Message}";
            AppLog.Write("cninfo query failed " + ex);
            ToastService.Error("巨潮查询失败", ex.Message);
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
            ToastService.Info("已载入已解析财报", record.Title);
        }
        catch (Exception ex)
        {
            StatusText = $"读取失败：{ex.Message}";
            AppLog.Write("filing history load failed " + ex);
            ToastService.Error("读取财报记录失败", ex.Message);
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
            ToastService.Success("已删除财报记录");
        }
        catch (Exception ex)
        {
            StatusText = $"删除失败：{ex.Message}";
            ToastService.Error("删除财报记录失败", ex.Message);
        }
    }

    [RelayCommand]
    private void OpenFolder()
    {
        try
        {
            StoragePaths.Ensure();
            Process.Start(new ProcessStartInfo { FileName = StoragePaths.Filings, UseShellExecute = true });
            ToastService.Info("已打开财报原件目录", StoragePaths.Filings);
        }
        catch (Exception ex)
        {
            StatusText = $"打开目录失败：{ex.Message}";
            ToastService.Error("打开财报原件目录失败", ex.Message);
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
            ToastService.Success("财报解析完成", $"{analysis.StockName} · {analysis.Summary}");
        }
        catch (Exception ex)
        {
            StatusText = $"解析失败：{ex.Message}";
            AppLog.Write("filing analyze failed " + ex);
            ToastService.Error("财报解析失败", ex.Message);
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
            RebuildFilteredHistory();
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
        ResetYoy();
        YoyCode = NormalizeCode(string.IsNullOrWhiteSpace(a.StockCode) ? CninfoCode : a.StockCode);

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

    // ------------------------------------------------------------------ 近 N 年环比

    private void ResetYoy()
    {
        _yoyVersion++;
        _yoyAutoStarted = false;
        ClearYoyResult();
        YoyStatusText = string.IsNullOrWhiteSpace(_analysis?.StockCode)
            ? "请输入 6 位 A 股代码后点击「计算 N 年环比」。"
            : "点击「计算 N 年环比」。";
    }

    private void ClearYoyResult()
    {
        HasYoy = false;
        IsYoyDetailOpen = false;
        YoySizeRows.Clear();
        YoyBalanceRows.Clear();
        YoyQualityRows.Clear();
        YoyHeadline = string.Empty;
        YoyRangeText = string.Empty;
        YoySourceText = string.Empty;
        YoyVerdictText = string.Empty;
        YoyVerdictTone = BadgeTone.Info;
        YoySummary = string.Empty;
        YoyRevenueCagrText = "—";
        YoyRevenueContext = string.Empty;
        YoyProfitCagrText = "—";
        YoyProfitContext = string.Empty;
        YoyOcfCagrText = "—";
        YoyOcfContext = string.Empty;
        YoyCategoryPoints = [];
        YoyGrowthCategoryPoints = [];
        YoyRevenueValues = [];
        YoyProfitValues = [];
        YoyOcfValues = [];
        YoyRevenueYoyValues = [];
        YoyProfitYoyValues = [];
        YoyGrossValues = [];
        YoyNetMarginValues = [];
        YoyRoeValues = [];
        HasYoyTrendChart = false;
        HasYoyGrowthChart = false;
        HasYoyMarginChart = false;
        HasYoyCashChart = false;
    }

    /// <summary>左侧导航：切回单财报研读（右面板显示上一次的分析页签）。</summary>
    [RelayCommand]
    private void OpenFiling() => ActiveTab = HasAnalysis ? _lastFilingTab : string.Empty;

    /// <summary>左侧导航：切到近 N 年环比主视图（右面板）。</summary>
    [RelayCommand]
    private void OpenYoy() => ActiveTab = "yoy";

    [RelayCommand]
    private void CloseYoy() => ActiveTab = HasAnalysis ? _lastFilingTab : string.Empty;

    /// <summary>已解析财报改为抽屉模式，不再占用左侧空间。</summary>
    [RelayCommand]
    private void OpenHistoryDrawer() => IsHistoryDrawerOpen = true;

    [RelayCommand]
    private void CloseHistoryDrawer() => IsHistoryDrawerOpen = false;

    [RelayCommand]
    private async Task LoadFromDrawerAsync(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;
        await SelectHistoryAsync(id).ConfigureAwait(true);
        if (_currentRecordId == id)
        {
            IsHistoryDrawerOpen = false;
            ActiveTab = HasAnalysis ? _lastFilingTab : string.Empty;
        }
    }

    [RelayCommand]
    private void OpenYoyDetail()
    {
        if (HasYoy)
            IsYoyDetailOpen = true;
    }

    [RelayCommand]
    private void CloseYoyDetail() => IsYoyDetailOpen = false;

    [RelayCommand]
    private async Task AnalyzeYoyAsync()
    {
        if (IsYoyBusy)
            return;
        var code = NormalizeCode(YoyCode);
        if (code.Length != 6)
        {
            YoyStatusText = "请输入 6 位 A 股代码（默认取当前解析财报的股票代码），例如 600519。";
            return;
        }

        var years = FilingYoyAnalyzer.NormalizeYears(ParseInt(YoyYearsText, 5));
        YoyYearsText = years.ToString(CultureInfo.InvariantCulture);
        var version = ++_yoyVersion;
        try
        {
            IsYoyBusy = true;
            YoyStatusText = $"正在获取 {code} 最近 {years} 个年度的财报数据并计算环比…";
            var series = await _data.GetFilingYearSeriesAsync(code, years).ConfigureAwait(true);
            if (version != _yoyVersion)
                return;
            if (series.Source == "unavailable" || series.Rows.Count == 0)
            {
                ClearYoyResult();
                YoyStatusText = string.IsNullOrWhiteSpace(series.Note)
                    ? "年度财报数据获取失败（数据源不可用或超时），请稍后重试。"
                    : series.Note;
                ToastService.Warning("N 年环比未计算", YoyStatusText);
                return;
            }

            var fallbackName = code == NormalizeCode(_analysis?.StockCode) ? _analysis?.StockName : null;
            var analysis = FilingYoyAnalyzer.Analyze(series, years, fallbackName);
            if (version != _yoyVersion)
                return;
            ApplyYoy(analysis);
            try
            {
                var record = await _reports.SaveFilingYoyAsync(analysis).ConfigureAwait(true);
                if (version == _yoyVersion)
                    YoyStatusText = $"已按 {analysis.SourceLabel} 计算 {analysis.Rows.Count} 个年度环比，并生成报告「{record.Title}」。";
                if (version == _yoyVersion)
                    ToastService.Success("N 年环比计算完成", $"{analysis.Name}（{analysis.Code}）· {analysis.Rows.Count} 个年度 · 已生成报告");
            }
            catch (Exception ex)
            {
                AppLog.Write("filing yoy report save failed " + ex);
                if (version == _yoyVersion)
                    YoyStatusText = $"已按 {analysis.SourceLabel} 计算 {analysis.Rows.Count} 个年度环比（报告保存失败：{ex.Message}）。";
                if (version == _yoyVersion)
                    ToastService.Warning("N 年环比已计算，但报告保存失败", ex.Message);
            }
        }
        catch (Exception ex)
        {
            if (version == _yoyVersion)
            {
                ClearYoyResult();
                YoyStatusText = $"N 年环比计算失败：{ex.Message}";
                AppLog.Write("filing yoy failed " + ex);
                ToastService.Error("N 年环比计算失败", ex.Message);
            }
        }
        finally
        {
            IsYoyBusy = false;
        }
    }

    private void ApplyYoy(FilingYoyAnalysis a)
    {
        HasYoy = true;
        var newest = a.Rows.FirstOrDefault();
        var startYear = a.StartPeriod.Length >= 4 ? a.StartPeriod[..4] : a.StartPeriod;
        var endYear = a.EndPeriod.Length >= 4 ? a.EndPeriod[..4] : a.EndPeriod;

        YoyHeadline = $"{a.Name}（{a.Code}）· 近 {a.Years} 年年度环比";
        YoyRangeText = $"{startYear}–{endYear} · {a.Rows.Count} 个年度";
        YoySourceText = a.SourceLabel;
        YoyVerdictText = a.Verdict;
        YoyVerdictTone = a.VerdictTone switch
        {
            "good" => BadgeTone.Success,
            "warn" => BadgeTone.Warning,
            _ => BadgeTone.Info
        };
        YoySummary = a.Summary;
        YoyRevenueCagrText = SignedPct(a.RevenueCagrPct);
        YoyRevenueContext = $"区间累计 {SignedPct(a.RevenuePeriodChangePct)} · 最新环比 {SignedPct(newest?.RevenueYoyPct)}";
        YoyProfitCagrText = SignedPct(a.NetProfitCagrPct);
        YoyProfitContext = $"区间累计 {SignedPct(a.NetProfitPeriodChangePct)} · 最新环比 {SignedPct(newest?.NetProfitYoyPct)}";
        YoyOcfCagrText = SignedPct(a.OperatingCashFlowCagrPct);
        YoyOcfContext = $"区间累计 {SignedPct(a.OperatingCashFlowPeriodChangePct)} · 最新环比 {SignedPct(newest?.OperatingCashFlowYoyPct)}";

        YoySizeRows.Clear();
        foreach (var r in a.Rows)
        {
            YoySizeRows.Add(new DataGridRow(r.Year.ToString(CultureInfo.InvariantCulture))
            {
                { "year", r.Year.ToString(CultureInfo.InvariantCulture) },
                { "revenue", YiText(r.TotalRevenue) },
                { "revenueYoy", SignedPct(r.RevenueYoyPct) },
                { "profit", YiText(r.AttributableNetProfit) },
                { "profitYoy", SignedPct(r.NetProfitYoyPct) },
                { "deducted", YiText(r.DeductedNetProfit) },
                { "deductedYoy", SignedPct(r.DeductedNetProfitYoyPct) },
                { "ocf", YiText(r.OperatingCashFlow) },
                { "ocfYoy", SignedPct(r.OperatingCashFlowYoyPct) }
            });
        }

        YoyBalanceRows.Clear();
        foreach (var r in a.Rows)
        {
            YoyBalanceRows.Add(new DataGridRow($"{r.Year}-b")
            {
                { "year", r.Year.ToString(CultureInfo.InvariantCulture) },
                { "assets", YiText(r.TotalAssets) },
                { "assetsYoy", SignedPct(r.TotalAssetsYoyPct) },
                { "equity", YiText(r.ParentEquity) },
                { "equityYoy", SignedPct(r.ParentEquityYoyPct) },
                { "money", YiText(r.MonetaryFunds) },
                { "moneyYoy", SignedPct(r.MonetaryFundsYoyPct) },
                { "inventory", YiText(r.Inventory) },
                { "inventoryYoy", SignedPct(r.InventoryYoyPct) }
            });
        }

        YoyQualityRows.Clear();
        foreach (var r in a.Rows)
        {
            YoyQualityRows.Add(new DataGridRow($"{r.Year}-q")
            {
                { "year", r.Year.ToString(CultureInfo.InvariantCulture) },
                { "gross", PctText(r.GrossMarginPct) },
                { "grossChange", PointsText(r.GrossMarginChange) },
                { "netMargin", PctText(r.NetMarginPct) },
                { "roe", PctText(r.RoePct) },
                { "debt", PctText(r.DebtRatioPct) },
                { "quality", r.CashQuality is null ? "—" : r.CashQuality.Value.ToString("0.00", CultureInfo.InvariantCulture) },
                { "eps", r.BasicEps is null ? "—" : r.BasicEps.Value.ToString("0.00", CultureInfo.InvariantCulture) }
            });
        }

        BuildYoyCharts(a.Rows);
    }

    private void BuildYoyCharts(IReadOnlyList<FilingYoyRow> rows)
    {
        var asc = rows.OrderBy(r => r.Year).ToList();
        YoyCategoryPoints = asc.Select(r => CategoryPoint(r.Year)).ToArray();

        var hasRevenue = asc.Any(r => r.TotalRevenue is not null);
        YoyRevenueValues = asc.Select(r => (r.TotalRevenue ?? 0) / 1e8).ToArray();
        YoyProfitValues = asc.Select(r => (r.AttributableNetProfit ?? 0) / 1e8).ToArray();
        YoyOcfValues = asc.Select(r => (r.OperatingCashFlow ?? 0) / 1e8).ToArray();
        HasYoyTrendChart = asc.Count > 0 && (hasRevenue || asc.Any(r => r.AttributableNetProfit is not null));
        HasYoyCashChart = asc.Any(r => r.OperatingCashFlow is not null || r.AttributableNetProfit is not null);

        var growth = asc.Where(r => r.RevenueYoyPct is not null || r.NetProfitYoyPct is not null).ToList();
        YoyGrowthCategoryPoints = growth.Select(r => CategoryPoint(r.Year)).ToArray();
        YoyRevenueYoyValues = growth.Select(r => r.RevenueYoyPct ?? 0).ToArray();
        YoyProfitYoyValues = growth.Select(r => r.NetProfitYoyPct ?? 0).ToArray();
        HasYoyGrowthChart = growth.Count > 0;

        YoyGrossValues = asc.Select(r => r.GrossMarginPct ?? 0).ToArray();
        YoyNetMarginValues = asc.Select(r => r.NetMarginPct ?? 0).ToArray();
        YoyRoeValues = asc.Select(r => r.RoePct ?? 0).ToArray();
        HasYoyMarginChart = asc.Any(r => r.GrossMarginPct is not null || r.NetMarginPct is not null || r.RoePct is not null);
    }

    private static ChartPoint CategoryPoint(int year)
    {
        var text = year.ToString(CultureInfo.InvariantCulture);
        return new ChartPoint(text, 0)
        {
            Key = text,
            Label = $"{text} 年",
            AxisLabel = text
        };
    }

    private static string SignedPct(double? value) => value is null
        ? "—"
        : value.Value.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + "%";

    private static string PointsText(double? value) => value is null
        ? "—"
        : value.Value.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);

    private static string PctText(double? value) => value is null
        ? "—"
        : value.Value.ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static string YiText(double? value) => value is null
        ? "—"
        : (value.Value / 1e8).ToString("N2", CultureInfo.InvariantCulture);

    private static int ParseInt(string? text, int fallback)
        => int.TryParse((text ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;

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
