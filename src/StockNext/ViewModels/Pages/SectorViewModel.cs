using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StockNext.Data.Models;
using StockNext.Data.Services;
using StockNext.Services;
using TKCode.Arc;

namespace StockNext.ViewModels.Pages;

public sealed class ChainOption
{
    public ChainOption(SectorChain chain) => Chain = chain;

    public SectorChain Chain { get; }
    public string Id => Chain.Id;
    public string Name => Chain.Name;
    public string Summary => Chain.Summary;
    public string TierCountText => $"{Chain.Tiers.Count} 个环节";
}

public sealed class TierRow
{
    public TierRow(SectorTier tier, int index) => Tier = tier;

    public SectorTier Tier { get; }
    public string Title => Tier.Title;
    public string Description => Tier.Description;
    public string SectorsText => string.Join(" · ", Tier.Sectors);
}

/// <summary>板块图谱：左侧产业链列表，中间 Sankey 上下游流向，右侧环节与成分股。</summary>
public partial class SectorViewModel : ObservableObject
{
    private readonly IStockDataService _data;
    private readonly ReportService _reports;
    private readonly List<StockQuote> _allStocks = [];
    private readonly List<string> _sectorNames = [];
    private SectorChain? _chain;
    private bool _syncingSelection;
    private bool _syncingFilter;

    public SectorViewModel(IStockDataService data, ReportService reports)
    {
        _data = data;
        _reports = reports;
        foreach (var chain in SectorCatalog.Chains)
            Chains.Add(new ChainOption(chain));
        _syncingSelection = true;
        SelectedChain = Chains.FirstOrDefault(c => c.Id == SelectedChainId) ?? Chains.FirstOrDefault();
        _syncingSelection = false;
    }

    public ObservableCollection<ChainOption> Chains { get; } = [];
    public ObservableCollection<TierRow> Tiers { get; } = [];
    public ObservableCollection<StockRow> Stocks { get; } = [];
    public ObservableCollection<DataGridRow> GridRows { get; } = [];
    /// <summary>桑基图下方的环节筛选标签：名称 + 成分股家数。</summary>
    public ObservableCollection<SelectItem> SectorOptions { get; } = [];

    [ObservableProperty] private ChainOption? _selectedChain;
    [ObservableProperty] private string _selectedChainId = "semiconductor";
    [ObservableProperty] private string _chainName = "半导体产业链";
    [ObservableProperty] private string _chainSummary = string.Empty;
    [ObservableProperty] private string _sourceText = "实时行情";
    [ObservableProperty] private string _statusText = "选择一条产业链查看上下游。";
    [ObservableProperty] private string _stocksTitle = "成分股";
    [ObservableProperty] private string _stocksCountText = "0 家";
    [ObservableProperty] private bool _isStocksFullScreen;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private IReadOnlyList<SankeyFlowNode> _sankeyNodes = [];
    [ObservableProperty] private IReadOnlyList<SankeyFlowLink> _sankeyLinks = [];
    [ObservableProperty] private IReadOnlyList<string> _sankeyColumns = ["上游", "中游", "下游"];
    [ObservableProperty] private string _hotSectorText = string.Empty;
    [ObservableProperty] private int _selectedSectorIndex;

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        if (_chain is null)
            await LoadAsync(SelectedChainId, ct);
    }

    [RelayCommand]
    private Task SelectChainAsync(string? id)
        => string.IsNullOrWhiteSpace(id) ? Task.CompletedTask : LoadAsync(id, CancellationToken.None);

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync(SelectedChainId, CancellationToken.None);

    [RelayCommand]
    private void ToggleStocksFullScreen() => IsStocksFullScreen = !IsStocksFullScreen;

    partial void OnSelectedChainChanged(ChainOption? value)
    {
        if (_syncingSelection || value is null || IsBusy)
            return;
        if (!string.Equals(value.Id, SelectedChainId, StringComparison.Ordinal))
            _ = LoadAsync(value.Id, CancellationToken.None);
    }

    partial void OnSelectedSectorIndexChanged(int value)
    {
        if (_syncingFilter)
            return;
        ApplyStockFilter();
    }

    [RelayCommand]
    private async Task GenerateReportAsync()
    {
        if (_chain is null || _chain.Source == "unavailable")
        {
            StatusText = _chain?.Note ?? "当前没有可用的实时成分股行情，无法生成产业链报告。";
            ToastService.Warning("无法生成产业链报告", StatusText);
            return;
        }

        try
        {
            IsBusy = true;
            var report = await _reports.SaveSectorAsync(_chain).ConfigureAwait(true);
            StatusText = $"报告已生成：{report.Title}";
            ToastService.Success("产业链报告已生成", report.Title);
        }
        catch (Exception ex)
        {
            StatusText = $"生成报告失败：{ex.Message}";
            ToastService.Error("生成产业链报告失败", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadAsync(string id, CancellationToken ct)
    {
        SelectedChainId = id;
        _syncingSelection = true;
        SelectedChain = Chains.FirstOrDefault(c => c.Id == id) ?? SelectedChain;
        _syncingSelection = false;
        try
        {
            IsBusy = true;
            StatusText = "正在载入产业链…";
            var chain = await _data.GetSectorChainAsync(id, ct).ConfigureAwait(true);
            Apply(chain);
            StatusText = chain.Source == "unavailable" && !string.IsNullOrWhiteSpace(chain.Note)
                ? chain.Note
                : "产业链已更新";
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            StatusText = $"加载失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Apply(SectorChain chain)
    {
        _chain = chain;
        ChainName = chain.Name;
        ChainSummary = chain.Summary;
        SourceText = chain.Source == "unavailable" ? "成分股行情未获取" : "Python 实时行情";
        HotSectorText = chain.Stocks.Count > 0
            ? $"领涨：{chain.Stocks[0].Name} {chain.Stocks[0].ChangePercent:+0.00;-0.00}%"
            : "暂无成分股行情";

        Tiers.Clear();
        for (var i = 0; i < chain.Tiers.Count; i++)
            Tiers.Add(new TierRow(chain.Tiers[i], i));

        var nodes = new List<SankeyFlowNode>();
        for (var i = 0; i < chain.Tiers.Count; i++)
        {
            foreach (var sector in chain.Tiers[i].Sectors)
            {
                if (nodes.All(n => n.Id != sector))
                    nodes.Add(new SankeyFlowNode(sector, sector, i));
            }
        }

        SankeyNodes = nodes;
        SankeyLinks = chain.Links
            .Where(l => l.Value > 0)
            .Select(l => new SankeyFlowLink(l.Source, l.Target, l.Value))
            .ToList();

        _allStocks.Clear();
        _allStocks.AddRange(chain.Stocks.OrderByDescending(s => s.ChangePercent));
        BuildSectorOptions(chain);
        ApplyStockFilter();
    }

    private void BuildSectorOptions(SectorChain chain)
    {
        _syncingFilter = true;
        try
        {
            SectorOptions.Clear();
            _sectorNames.Clear();

            var ordered = new List<string>();
            var counts = _allStocks
                .GroupBy(s => string.IsNullOrWhiteSpace(s.Sector) ? "未分类" : s.Sector, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            foreach (var tier in chain.Tiers)
            {
                foreach (var sector in tier.Sectors)
                {
                    if (!ordered.Contains(sector, StringComparer.Ordinal))
                        ordered.Add(sector);
                }
            }

            foreach (var sector in counts.Keys)
            {
                if (!ordered.Contains(sector, StringComparer.Ordinal))
                    ordered.Add(sector);
            }

            SectorOptions.Add(new SelectItem { Content = $"全部 {_allStocks.Count} 家", Value = string.Empty });
            foreach (var sector in ordered)
            {
                _sectorNames.Add(sector);
                SectorOptions.Add(new SelectItem
                {
                    Content = $"{sector} {counts.GetValueOrDefault(sector)} 家",
                    Value = sector
                });
            }

            // 先复位再置 0，强制通知 ChipGroup 把「全部」标记为选中。
            SelectedSectorIndex = -1;
            SelectedSectorIndex = 0;
        }
        finally
        {
            _syncingFilter = false;
        }
    }

    private void ApplyStockFilter()
    {
        var sector = SelectedSectorIndex > 0 && SelectedSectorIndex <= _sectorNames.Count
            ? _sectorNames[SelectedSectorIndex - 1]
            : null;

        Stocks.Clear();
        GridRows.Clear();
        foreach (var quote in _allStocks)
        {
            if (sector is not null && !string.Equals(quote.Sector, sector, StringComparison.Ordinal))
                continue;

            Stocks.Add(new StockRow(quote));
            GridRows.Add(new DataGridRow(quote.Code)
            {
                { "code", quote.Code },
                { "name", quote.Name },
                { "sector", string.IsNullOrWhiteSpace(quote.Sector) ? sector ?? "未分类" : quote.Sector },
                { "price", (decimal)quote.Price },
                { "change", (decimal)quote.ChangePercent },
                { "turnover", (decimal)quote.TurnoverRate },
                { "pe", (decimal)quote.Pe },
                { "signals", string.Join(" · ", quote.Signals) }
            });
        }

        StocksTitle = sector is null ? "成分股" : $"成分股 · {sector}";
        StocksCountText = sector is null
            ? $"共 {GridRows.Count} 家"
            : $"{GridRows.Count} 家 / 共 {_allStocks.Count} 家";
    }
}
