using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StockNext.Data.Models;
using StockNext.Data.Serialization;
using StockNext.Data.Services;
using StockNext.Storage.Models;
using StockNext.Storage.Sqlite;

namespace StockNext.ViewModels.Pages;

public sealed class AiIdeaRow
{
    public AiIdeaRow(AiIdeaRecord record) => Record = record;

    public AiIdeaRecord Record { get; }
    public string Id => Record.Id;
    public string Prompt => Record.Prompt;
    public string Reply => Record.Reply;
    public string SourceText => Record.Source == "ai" ? "大模型" : "本地规则";
    public string CreatedText => Record.CreatedAt.ToString("MM-dd HH:mm");
    public string Title => Record.Prompt.Length <= 46 ? Record.Prompt : Record.Prompt[..46] + "…";
}

/// <summary>AI 投研：自然语言想法 -> 策略步骤，历史保存到 SQLite，可随时重新载入脑图。</summary>
public partial class AiViewModel : ObservableObject
{
    private static readonly StockJsonContext Json = StockJsonContext.Default;
    private readonly IAiStrategyService _ai;
    private readonly StockDatabase _database;
    private AiStrategyPlan? _plan;
    private bool _loaded;

    public AiViewModel(IAiStrategyService ai, StockDatabase database)
    {
        _ai = ai;
        _database = database;
    }

    /// <summary>请求把生成的策略载入脑图工作台。</summary>
    public event EventHandler<AiStrategyPlan>? PlanRequested;

    public ObservableCollection<AiIdeaRow> History { get; } = [];

    public bool HasHistory => History.Count > 0;

    public IReadOnlyList<string> Examples { get; } =
    [
        "半导体里放量上涨、RSI 40–70 的股票",
        "低估值银行股，市值 500 亿以上，站上 20 日线",
        "新能源车产业链中市值 100–3000 亿、换手活跃的股票",
        "白酒和食品饮料里回调超过 3%、市盈率低于 35 的标的"
    ];

    [ObservableProperty] private string _prompt = "半导体里放量上涨、RSI 40–70、市盈率低于 60 的股票";
    [ObservableProperty] private string _statusText = "描述你的想法，AI 会把它拆成可运行的选股漏斗。";
    [ObservableProperty] private string _replyText = string.Empty;
    [ObservableProperty] private string _planSummary = string.Empty;
    [ObservableProperty] private string _sourceText = "本地规则";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _hasPlan;
    [ObservableProperty] private bool _aiConfigured;

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        AiConfigured = _ai.IsConfigured;
        StatusText = AiConfigured
            ? "已配置 AI 接口；生成后会保存到历史，并可一键载入策略工作台。"
            : "未配置 AI Key：当前用本地规则解析。到设置页填写 Base URL / Key / Model 可启用大模型。";
        if (_loaded)
            return;
        _loaded = true;
        await LoadHistoryAsync(ct).ConfigureAwait(true);
    }

    [RelayCommand]
    private void UseExample(string? example)
    {
        if (!string.IsNullOrWhiteSpace(example))
            Prompt = example;
    }

    [RelayCommand]
    private async Task GenerateAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(Prompt))
            return;

        try
        {
            IsBusy = true;
            StatusText = "正在理解你的想法…";
            _plan = await _ai.GenerateAsync(Prompt).ConfigureAwait(true);
            ShowPlan(_plan);

            var record = new AiIdeaRecord
            {
                Prompt = Prompt.Trim(),
                Reply = _plan.Reply,
                PlanJson = JsonSerializer.Serialize(_plan, Json.AiStrategyPlan!),
                Source = _plan.Source,
                CreatedAt = DateTime.Now
            };
            await _database.AddAiIdeaAsync(record).ConfigureAwait(true);
            await LoadHistoryAsync().ConfigureAwait(true);
            StatusText = "策略已生成，并保存到历史。";
        }
        catch (Exception ex)
        {
            StatusText = $"生成失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task LoadIdeaAsync(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;

        var record = await _database.GetAiIdeaAsync(id).ConfigureAwait(true);
        if (record is null)
            return;

        try
        {
            var plan = JsonSerializer.Deserialize(record.PlanJson, Json.AiStrategyPlan!);
            if (plan is null)
                return;
            Prompt = record.Prompt;
            ShowPlan(plan);
            StatusText = $"已载入历史：{record.CreatedAt:MM-dd HH:mm}";
        }
        catch (JsonException ex)
        {
            StatusText = $"历史记录损坏：{ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ApplyPlanAsync()
    {
        if (_plan is null)
            return;
        StatusText = "正在载入策略工作台…";
        PlanRequested?.Invoke(this, _plan);
        await Task.CompletedTask;
    }

    [RelayCommand]
    private async Task DeleteIdeaAsync(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;
        await _database.DeleteAiIdeaAsync(id).ConfigureAwait(true);
        await LoadHistoryAsync().ConfigureAwait(true);
        StatusText = "历史已删除。";
    }

    private void ShowPlan(AiStrategyPlan plan)
    {
        _plan = plan;
        SourceText = plan.Source == "ai" ? "大模型生成" : "本地规则";
        ReplyText = plan.Reply;
        PlanSummary = $"{plan.Name} · {plan.Steps.Count} 个节点\n{plan.Summary}";
        HasPlan = true;
    }

    private async Task LoadHistoryAsync(CancellationToken ct = default)
    {
        History.Clear();
        foreach (var record in await _database.ListAiIdeasAsync(ct).ConfigureAwait(true))
            History.Add(new AiIdeaRow(record));
        OnPropertyChanged(nameof(HasHistory));
    }
}
