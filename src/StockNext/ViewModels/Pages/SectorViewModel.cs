using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StockNext.Data.Models;
using StockNext.Data.Services;
using StockNext.Services;
using TKCode.Arc;

namespace StockNext.ViewModels.Pages;

public sealed partial class ChainOption : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public ChainOption(SectorChain chain) => Chain = chain;

    public SectorChain Chain { get; }
    public string Id => Chain.Id;
    public string Name => Chain.Name;
    public string Summary => Chain.Summary;

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private bool _isSelected;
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
    private SectorChain? _chain;

    public SectorViewModel(IStockDataService data, ReportService reports)
    {
        _data = data;
        _reports = reports;
        foreach (var chain in DemoData.Chains)
            Chains.Add(new ChainOption(chain));
    }

    public ObservableCollection<ChainOption> Chains { get; } = [];
    public ObservableCollection<TierRow> Tiers { get; } = [];
    public ObservableCollection<StockRow> Stocks { get; } = [];
    public ObservableCollection<DataGridRow> GridRows { get; } = [];

    [ObservableProperty] private string _selectedChainId = "semiconductor";
    [ObservableProperty] private string _chainName = "半导体产业链";
    [ObservableProperty] private string _chainSummary = string.Empty;
    [ObservableProperty] private string _sourceText = "演示数据";
    [ObservableProperty] private string _statusText = "选择一条产业链查看上下游。";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private IReadOnlyList<SankeyFlowNode> _sankeyNodes = [];
    [ObservableProperty] private IReadOnlyList<SankeyFlowLink> _sankeyLinks = [];
    [ObservableProperty] private IReadOnlyList<string> _sankeyColumns = ["上游", "中游", "下游"];
    [ObservableProperty] private string _hotSectorText = string.Empty;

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
    private async Task GenerateReportAsync()
    {
        if (_chain is null)
            return;

        try
        {
            IsBusy = true;
            var report = await _reports.SaveSectorAsync(_chain).ConfigureAwait(true);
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

    private async Task LoadAsync(string id, CancellationToken ct)
    {
        SelectedChainId = id;
        try
        {
            IsBusy = true;
            StatusText = "正在载入产业链…";
            var chain = await _data.GetSectorChainAsync(id, ct).ConfigureAwait(true);
            var demo = DemoData.Chains.FirstOrDefault(c => c.Id == id);
            if (chain.Stocks.Count == 0 && demo is not null)
                chain.Stocks = demo.Stocks;
            Apply(chain);
            StatusText = "产业链已更新";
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
        foreach (var option in Chains)
            option.IsSelected = string.Equals(option.Id, chain.Id, StringComparison.Ordinal);

        _chain = chain;
        ChainName = chain.Name;
        ChainSummary = chain.Summary;
        SourceText = chain.Source == "demo" ? "内置演示数据" : "Python 实时行情";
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

        Stocks.Clear();
        GridRows.Clear();
        foreach (var quote in chain.Stocks)
        {
            Stocks.Add(new StockRow(quote));
            GridRows.Add(new DataGridRow(quote.Code)
            {
                { "code", quote.Code },
                { "name", quote.Name },
                { "price", (decimal)quote.Price },
                { "change", (decimal)quote.ChangePercent },
                { "turnover", (decimal)quote.TurnoverRate },
                { "pe", (decimal)quote.Pe },
                { "signals", string.Join(" · ", quote.Signals) }
            });
        }
    }
}
