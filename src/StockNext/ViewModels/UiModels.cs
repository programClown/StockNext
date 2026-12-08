using StockNext.Data.Models;
using TKCode.Arc;

namespace StockNext.ViewModels;

/// <summary>列表里的一行股票：把 Data 层 DTO 转成可直接绑定的文本与状态。</summary>
public sealed class StockRow
{
    public StockRow(StockQuote quote) => Quote = quote;

    public StockQuote Quote { get; }
    public string Code => Quote.Code;
    public string Name => Quote.Name;
    public string Sector => string.IsNullOrWhiteSpace(Quote.Sector) ? "—" : Quote.Sector;
    public string PriceText => Quote.Price.ToString("N2");
    public string ChangeText => Quote.ChangePercent >= 0 ? $"+{Quote.ChangePercent:0.00}%" : $"{Quote.ChangePercent:0.00}%";
    public string TurnoverText => $"{Quote.TurnoverRate:0.00}%";
    public string PeText => Quote.Pe <= 0 ? "—" : Quote.Pe.ToString("0.0");
    public string RsiText => Quote.Rsi14.ToString("0.0");
    public string MarketCapText => $"{Quote.MarketCap:N0} 亿";
    public string SignalText => string.Join(" · ", Quote.Signals);
    public bool IsUp => Quote.ChangePercent > 0;
    public bool IsDown => Quote.ChangePercent < 0;
    public bool IsFlat => Math.Abs(Quote.ChangePercent) < 0.0001;
    public BadgeTone Tone => IsUp ? BadgeTone.Danger : IsDown ? BadgeTone.Success : BadgeTone.Neutral;
    public string AboveMaText => Quote.Price >= Quote.Ma20 ? "站上 20 日线" : "跌破 20 日线";
}

public sealed class SectorRow
{
    public SectorRow(SectorPerformance performance) => Performance = performance;

    public SectorPerformance Performance { get; }
    public string Name => Performance.Name;
    public string ChangeText => Performance.ChangePercent >= 0
        ? $"+{Performance.ChangePercent:0.00}%"
        : $"{Performance.ChangePercent:0.00}%";
    public string Leader => string.IsNullOrWhiteSpace(Performance.LeaderName)
        ? "—"
        : $"{Performance.LeaderName} {Performance.LeaderCode}";
    public string InflowText => $"{Performance.NetInflow:N1} 亿";
    public bool IsUp => Performance.ChangePercent > 0;
    public bool IsDown => Performance.ChangePercent < 0;
    public BadgeTone Tone => IsUp ? BadgeTone.Danger : IsDown ? BadgeTone.Success : BadgeTone.Neutral;
}

public sealed partial class ReportRow : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public ReportRow(StockNext.Storage.Models.ReportRecord record) => Record = record;

    public StockNext.Storage.Models.ReportRecord Record { get; }

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private bool _isSelected;
    public string Id => Record.Id;
    public string Title => Record.Title;
    public string Summary => Record.Summary;
    public string CreatedText => Record.CreatedAt.ToString("MM-dd HH:mm");
    public string KindText => Record.Kind switch
    {
        "screen" => "选股",
        "sector" => "产业链",
        _ => "复盘"
    };
}

public sealed class ScriptRow
{
    public ScriptRow(StockNext.Data.Services.ScriptDescriptor descriptor) => Descriptor = descriptor;

    public StockNext.Data.Services.ScriptDescriptor Descriptor { get; }
    public string FileName => Descriptor.FileName;
    public string Name => Descriptor.DisplayName;
    public string Description => string.IsNullOrWhiteSpace(Descriptor.Description) ? FileName : Descriptor.Description;
    public string KindText => Descriptor.IsBuiltin ? "内置" : "自定义";
}

public sealed class DependencyRow
{
    public DependencyRow(StockNext.Data.Models.PythonDependencyStatus status) => Status = status;

    public StockNext.Data.Models.PythonDependencyStatus Status { get; }
    public string Name => Status.Name;
    public string RequirementText => string.IsNullOrWhiteSpace(Status.Requirement)
        ? "未指定版本"
        : $"需要 {Status.Requirement}";
    public string InstalledText => string.IsNullOrWhiteSpace(Status.InstalledVersion)
        ? "未安装"
        : $"已安装 {Status.InstalledVersion}";
    public string StateText => Status.StateText;
    public BadgeTone Tone => Status.State switch
    {
        "ok" => BadgeTone.Success,
        "outdated" => BadgeTone.Warning,
        "missing" => BadgeTone.Danger,
        _ => BadgeTone.Neutral
    };
}

public sealed class StrategyRow
{
    public StrategyRow(StockNext.Storage.Models.StrategyRecord record) => Record = record;

    public StockNext.Storage.Models.StrategyRecord Record { get; }
    public string Id => Record.Id;
    public string Name => Record.Name;
    public string UpdatedText => Record.UpdatedAt.ToString("MM-dd HH:mm");

    public override string ToString() => Name;
}
