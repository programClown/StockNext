using System.Collections.ObjectModel;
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
    private readonly IConfigStore _config;
    private readonly StockDatabase _database;
    private AiStrategyPlan? _plan;
    private bool _loaded;

    public AiViewModel(IAiStrategyService ai, IConfigStore config, StockDatabase database)
    {
        _ai = ai;
        _config = config;
        _database = database;
        AiProvider = AiProviders.Normalize(config.Current.AiProvider);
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
    [ObservableProperty] private string _aiProvider = AiProviders.DeepSeek;

    public bool IsDeepSeekProvider => AiProviders.Normalize(AiProvider) == AiProviders.DeepSeek;
    public bool IsCcSwitchProvider => AiProviders.Normalize(AiProvider) == AiProviders.CcSwitch;
    public string ProviderDisplayName => AiProviders.DisplayName(AiProvider);

    partial void OnAiProviderChanged(string value)
    {
        OnPropertyChanged(nameof(IsDeepSeekProvider));
        OnPropertyChanged(nameof(IsCcSwitchProvider));
        OnPropertyChanged(nameof(ProviderDisplayName));
    }

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        AiProvider = AiProviders.Normalize(_config.Current.AiProvider);
        RefreshProviderState();
        if (_loaded)
            return;
        _loaded = true;
        await LoadHistoryAsync(ct).ConfigureAwait(true);
    }

    private void RefreshProviderState()
    {
        AiConfigured = _ai.IsConfigured;
        var name = AiProviders.DisplayName(AiProvider);
        StatusText = AiConfigured
            ? $"当前接口：{name}"
            : $"当前接口：{name}（未配置 Key，使用本地规则）";
    }

    /// <summary>AI 投研页直接切换接口：DeepSeek API / CC Switch · OpenCode Go，保存到 config.json。</summary>
    [RelayCommand]
    private async Task SwitchProviderAsync(string? provider)
    {
        if (string.IsNullOrWhiteSpace(provider))
            return;
        var normalized = AiProviders.Normalize(provider);
        if (normalized == AiProviders.Normalize(_config.Current.AiProvider) && AiProvider == normalized)
            return;

        var config = _config.Current;
        config.AiProvider = normalized;
        try
        {
            await _config.SaveAsync(config).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppLog.Write("save ai provider failed " + ex);
            ToastService.Error("切换 AI 接口失败", ex.Message);
            return;
        }

        AiProvider = normalized;
        RefreshProviderState();
        var name = AiProviders.DisplayName(normalized);
        if (_ai.IsConfigured)
            ToastService.Success($"已切换到 {name}", $"生成策略将调用 {name}。");
        else
            ToastService.Warning($"已切换到 {name}", "该接口尚未配置 Key，将使用本地规则解析。");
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
            if (_plan.Source == "ai")
                ToastService.Success("策略已生成", $"{_plan.Name} · {AiProviders.DisplayName(AiProvider)}");
            else
                ToastService.Warning("已用本地规则解析", "大模型未返回有效策略，可检查 AI 接口或 Key 后重试。");
        }
        catch (Exception ex)
        {
            StatusText = $"生成失败：{ex.Message}";
            ToastService.Error("策略生成失败", ex.Message);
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
            ToastService.Info("已载入历史策略", record.Prompt.Length <= 40 ? record.Prompt : record.Prompt[..40] + "…");
        }
        catch (JsonException ex)
        {
            StatusText = $"历史记录损坏：{ex.Message}";
            ToastService.Error("历史记录损坏", ex.Message);
        }
    }

    [RelayCommand]
    private async Task ApplyPlanAsync()
    {
        if (_plan is null)
            return;
        StatusText = "正在载入策略工作台…";
        PlanRequested?.Invoke(this, _plan);
        ToastService.Success("已载入策略工作台", _plan.Name);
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
        ToastService.Success("历史已删除");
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
