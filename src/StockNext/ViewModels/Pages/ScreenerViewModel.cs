using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StockNext.Data.Models;
using StockNext.Data.Services;
using StockNext.Services;
using TKCode.Arc;

namespace StockNext.ViewModels.Pages;

public partial class ScreenerViewModel : ObservableObject
{
    private readonly IStockDataService _data;
    private readonly ReportService _reports;
    private ScreenResult? _lastResult;

    public ScreenerViewModel(IStockDataService data, ReportService reports)
    {
        _data = data;
        _reports = reports;
        Sectors = ["全部行业", .. DemoData.SectorCatalog()];
    }

    public List<string> Sectors { get; }
    public ObservableCollection<StockRow> Rows { get; } = [];
    public ObservableCollection<DataGridRow> GridRows { get; } = [];

    [ObservableProperty] private string _selectedUniverse = "all";
    [ObservableProperty] private string _selectedSector = "全部行业";
    [ObservableProperty] private string _minChange = string.Empty;
    [ObservableProperty] private string _maxChange = string.Empty;
    [ObservableProperty] private string _minPe = string.Empty;
    [ObservableProperty] private string _maxPe = string.Empty;
    [ObservableProperty] private string _minCap = string.Empty;
    [ObservableProperty] private string _maxCap = string.Empty;
    [ObservableProperty] private string _minTurnover = string.Empty;
    [ObservableProperty] private string _minVolumeRatio = string.Empty;
    [ObservableProperty] private string _rsiMin = string.Empty;
    [ObservableProperty] private string _rsiMax = string.Empty;
    [ObservableProperty] private string _maMode = "any";
    [ObservableProperty] private string _keyword = string.Empty;
    [ObservableProperty] private string _limit = "50";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusText = "设置条件后点击「开始选股」。";
    [ObservableProperty] private string _resultCaption = "尚未运行";
    [ObservableProperty] private string _sourceText = "演示数据";
    [ObservableProperty] private string _conditionsText = "全市场扫描";
    [ObservableProperty] private bool _hasResult;

    public Task ActivateAsync(CancellationToken ct = default)
    {
        // 首次进入不自动扫全市场：页面立刻可用，用户点「开始选股」再计算。
        if (!HasResult)
            StatusText = "设置条件后点击「开始选股」。";
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task RunAsync() => RunCoreAsync(CancellationToken.None);

    private async Task RunCoreAsync(CancellationToken ct)
    {
        if (IsBusy)
            return;

        try
        {
            IsBusy = true;
            StatusText = "正在扫描…";
            var request = BuildRequest();
            var result = await _data.ScreenAsync(request, "手动筛选", ct).ConfigureAwait(true);
            Apply(result);
            StatusText = "选股完成";
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            StatusText = $"选股失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Reset()
    {
        SelectedUniverse = "all";
        SelectedSector = "全部行业";
        MinChange = MaxChange = MinPe = MaxPe = MinCap = MaxCap = string.Empty;
        MinTurnover = MinVolumeRatio = RsiMin = RsiMax = Keyword = string.Empty;
        MaMode = "any";
        Limit = "50";
        StatusText = "已重置条件。";
    }

    [RelayCommand]
    private async Task GenerateReportAsync()
    {
        if (_lastResult is null)
            return;

        try
        {
            IsBusy = true;
            var report = await _reports.SaveScreenAsync(_lastResult, "手动筛选").ConfigureAwait(true);
            StatusText = $"报告已生成：{report.Title}";
        }
        catch (Exception ex)
        {
            StatusText = $"生成报告失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private ScreenRequest BuildRequest()
    {
        var steps = new List<StrategyStep>();
        if (SelectedSector != "全部行业")
            steps.Add(Step("sector", "行业过滤", $"只看 {SelectedSector}", ("sector", SelectedSector)));
        AddRange(steps, "change", "涨跌幅", "min", MinChange, "max", MaxChange);
        AddRange(steps, "pe", "市盈率", "min", MinPe, "max", MaxPe);
        AddRange(steps, "cap", "总市值", "min", MinCap, "max", MaxCap);
        AddRange(steps, "rsi", "RSI", "min", RsiMin, "max", RsiMax);
        AddRange(steps, "turnover", "换手率", "min", MinTurnover);
        AddRange(steps, "volume", "量比", "min", MinVolumeRatio);
        if (MaMode is "above" or "below")
            steps.Add(Step("ma", "均线", MaMode == "above" ? "站上 20 日线" : "跌破 20 日线", ("mode", MaMode)));
        if (!string.IsNullOrWhiteSpace(Keyword))
            steps.Add(Step("keyword", "关键词", Keyword.Trim(), ("keyword", Keyword.Trim())));

        var limit = int.TryParse(Limit, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 50;
        return new ScreenRequest
        {
            Universe = SelectedUniverse,
            Limit = Math.Clamp(limit, 1, 500),
            Steps = steps
        };
    }

    private static StrategyStep Step(string kind, string title, string description,
        params (string Key, string Value)[] parameters)
        => new()
        {
            Kind = kind,
            Title = title,
            Description = description,
            Params = parameters.ToDictionary(p => p.Key, p => p.Value)
        };

    private static void AddRange(List<StrategyStep> steps, string kind, string title, string minKey, string min,
        string? maxKey = null, string? max = null)
    {
        if (string.IsNullOrWhiteSpace(min) && string.IsNullOrWhiteSpace(max))
            return;

        var parameters = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(min))
            parameters[minKey] = min.Trim();
        if (maxKey is not null && !string.IsNullOrWhiteSpace(max))
            parameters[maxKey] = max.Trim();
        steps.Add(new StrategyStep
        {
            Kind = kind,
            Title = title,
            Description = Describe(parameters),
            Params = parameters
        });
    }

    private static string Describe(Dictionary<string, string> parameters)
    {
        var min = parameters.GetValueOrDefault("min", "");
        var max = parameters.GetValueOrDefault("max", "");
        return $"{(min.Length > 0 ? $"≥ {min}" : "")}{(min.Length > 0 && max.Length > 0 ? "，" : "")}{(max.Length > 0 ? $"≤ {max}" : "")}";
    }

    private void Apply(ScreenResult result)
    {
        _lastResult = result;
        Rows.Clear();
        GridRows.Clear();
        foreach (var quote in result.Rows)
        {
            Rows.Add(new StockRow(quote));
            GridRows.Add(new DataGridRow(quote.Code)
            {
                { "code", quote.Code },
                { "name", quote.Name },
                { "sector", string.IsNullOrWhiteSpace(quote.Sector) ? "—" : quote.Sector },
                { "price", (decimal)quote.Price },
                { "change", (decimal)quote.ChangePercent },
                { "turnover", (decimal)quote.TurnoverRate },
                { "pe", (decimal)quote.Pe },
                { "rsi", (decimal)quote.Rsi14 },
                { "signals", string.Join(" · ", quote.Signals) }
            });
        }

        ResultCaption = $"命中 {result.Matched} 只 / 扫描 {result.Scanned} 只";
        SourceText = result.Source switch
        {
            "demo" => "内置演示数据",
            "tushare" => "Tushare Pro 实时选股",
            _ => "Python 实时选股"
        };
        ConditionsText = string.Join("；", result.Conditions);
        HasResult = true;
        if (!string.IsNullOrWhiteSpace(result.Note))
            StatusText = result.Note;
    }
}
