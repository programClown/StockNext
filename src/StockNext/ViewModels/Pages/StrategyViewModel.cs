using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StockNext.Data.Models;
using StockNext.Data.Serialization;
using StockNext.Data.Services;
using StockNext.Services;
using StockNext.Storage.Models;
using StockNext.Storage.Sqlite;
using TKCode.Arc;

namespace StockNext.ViewModels.Pages;

/// <summary>
/// 策略脑图工作台：WorkflowCanvas 负责拖拽、连线与撤销；这里负责节点的业务参数、
/// 序列化到 SQLite、按图运行选股并生成报告。
/// </summary>
public partial class StrategyViewModel : ObservableObject
{
    private static readonly StockJsonContext Json = StockJsonContext.Default;
    private readonly IStockDataService _data;
    private readonly ReportService _reports;
    private readonly StockDatabase _database;
    private readonly Dictionary<string, StrategyStep> _steps = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _loadingSelection;
    private bool _activated;
    private ScreenResult? _lastResult;

    public StrategyViewModel(IStockDataService data, ReportService reports, StockDatabase database)
    {
        _data = data;
        _reports = reports;
        _database = database;
    }

    public WorkflowGraph Graph { get; } = new();
    public ObservableCollection<StrategyRow> Strategies { get; } = [];
    public ObservableCollection<StockRow> Rows { get; } = [];
    public ObservableCollection<DataGridRow> GridRows { get; } = [];

    public bool HasSelectedNode => SelectedNode is not null;
    public bool HasStrategyId => !string.IsNullOrWhiteSpace(StrategyId);

    partial void OnSelectedNodeChanged(WorkflowNode? value) => OnPropertyChanged(nameof(HasSelectedNode));

    partial void OnStrategyIdChanged(string value) => OnPropertyChanged(nameof(HasStrategyId));

    public static IReadOnlyList<string> KindOptions { get; } =
        ["universe", "sector", "price", "change", "pe", "cap", "turnover", "volume", "rsi", "ma", "keyword", "sort", "report"];

    [ObservableProperty] private string _strategyId = string.Empty;
    [ObservableProperty] private StrategyRow? _selectedStrategy;
    [ObservableProperty] private string _strategyName = "我的策略";
    [ObservableProperty] private string _strategyDescription = "从股票池开始，逐层过滤，最后输出报告。";
    [ObservableProperty] private WorkflowNode? _selectedNode;
    [ObservableProperty] private string _selectedStepKind = "universe";
    [ObservableProperty] private string _paramALabel = "参数";
    [ObservableProperty] private string _paramBLabel = "参数";
    [ObservableProperty] private string _paramA = string.Empty;
    [ObservableProperty] private string _paramB = string.Empty;
    [ObservableProperty] private bool _showParamA;
    [ObservableProperty] private bool _showParamB;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isDirty;
    [ObservableProperty] private string _statusText = "拖拽节点、连线，然后运行策略。";
    [ObservableProperty] private string _runCaption = "尚未运行";
    [ObservableProperty] private string _sourceText = "演示数据";
    [ObservableProperty] private bool _hasResult;

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        if (_activated)
            return;
        _activated = true;

        await LoadListAsync(ct).ConfigureAwait(true);
        if (Strategies.Count > 0)
        {
            SelectedStrategy = Strategies[0];
            await LoadCoreAsync(Strategies[0].Id, ct).ConfigureAwait(true);
        }
        else
        {
            SeedDefaultGraph();
        }
    }

    partial void OnSelectedStrategyChanged(StrategyRow? value)
    {
        if (value is not null && !string.Equals(value.Id, StrategyId, StringComparison.Ordinal))
            _ = LoadAsync(value.Id);
    }

    // ---------------- 画布事件（由 View 转发） ----------------

    public void OnSelectionChanged(IEnumerable<WorkflowNode> added)
    {
        var node = added.LastOrDefault();
        if (node is null)
            return;
        SelectNode(node);
    }

    public void OnGraphEdited()
    {
        IsDirty = true;
        SyncStepsFromGraph();
        StatusText = "画布已修改，记得保存。";
    }

    private void SelectNode(WorkflowNode node)
    {
        _loadingSelection = true;
        try
        {
            SelectedNode = node;
            SelectedStepKind = node.Kind ?? "universe";
            LoadNodeParameters(node);
        }
        finally
        {
            _loadingSelection = false;
        }
    }

    // ---------------- 节点操作 ----------------

    [RelayCommand]
    private void AddNode(string? kind)
    {
        if (string.IsNullOrWhiteSpace(kind))
            return;

        var (title, description) = Defaults(kind);
        var id = Guid.NewGuid().ToString("N");
        var node = new WorkflowNode(id, title)
        {
            Kind = kind,
            Description = description,
            Icon = IconFor(kind),
            Appearance = kind is "report" or "sort" ? WorkflowNodeAppearance.Standard : WorkflowNodeAppearance.Compact
        };

        using (Graph.History.BeginGroup())
        {
            Graph.Nodes.Add(node);
            var previous = SelectedNode ?? Graph.Nodes.LastOrDefault(n => n != node);
            if (previous is not null)
                Graph.Connect(previous, node);
        }

        _steps[id] = CreateStep(kind, title, description, id);
        IsDirty = true;
        SelectNode(node);
        StatusText = $"已添加「{title}」。";
    }

    [RelayCommand]
    private void DeleteSelected()
    {
        if (SelectedNode is null)
            return;

        var node = SelectedNode;
        using (Graph.History.BeginGroup())
            Graph.Nodes.Remove(node);
        _steps.Remove(node.Id);
        SelectedNode = null;
        IsDirty = true;
        StatusText = "已删除节点。";
    }

    partial void OnSelectedStepKindChanged(string value)
    {
        if (_loadingSelection || SelectedNode is null || string.IsNullOrWhiteSpace(value))
            return;

        var (title, description) = Defaults(value);
        SelectedNode.Kind = value;
        SelectedNode.Title = title;
        SelectedNode.Description = description;
        SelectedNode.Icon = IconFor(value);
        SelectedNode.Appearance = value is "report" or "sort"
            ? WorkflowNodeAppearance.Standard
            : WorkflowNodeAppearance.Compact;

        if (!_steps.TryGetValue(SelectedNode.Id, out var step))
        {
            step = CreateStep(value, title, description, SelectedNode.Id);
            _steps[SelectedNode.Id] = step;
        }
        else
        {
            step.Kind = value;
            step.Title = title;
            step.Description = description;
            step.Params = DefaultParams(value);
        }

        LoadNodeParameters(SelectedNode);
        IsDirty = true;
    }

    partial void OnParamAChanged(string value) => ApplyParameters();

    partial void OnParamBChanged(string value) => ApplyParameters();

    private void LoadNodeParameters(WorkflowNode node)
    {
        if (!_steps.TryGetValue(node.Id, out var step))
        {
            step = CreateStep(node.Kind ?? "universe", node.Title, node.Description ?? string.Empty, node.Id);
            _steps[node.Id] = step;
        }

        (ParamALabel, ParamBLabel, ShowParamA, ShowParamB) = step.Kind switch
        {
            "sector" => ("行业", "", true, false),
            "price" => ("最低价", "最高价", true, true),
            "change" => ("最小涨跌幅 %", "最大涨跌幅 %", true, true),
            "pe" => ("最小 PE", "最大 PE", true, true),
            "cap" => ("最小市值(亿)", "最大市值(亿)", true, true),
            "turnover" => ("最小换手率 %", "", true, false),
            "volume" => ("最小量比", "", true, false),
            "rsi" => ("RSI 下限", "RSI 上限", true, true),
            "ma" => ("above / below", "", true, false),
            "keyword" => ("关键词", "", true, false),
            "sort" => ("排序字段 change/turnover/cap/pe/volume", "倒序 true/false", true, true),
            _ => ("", "", false, false)
        };

        _loadingSelection = true;
        try
        {
            ParamA = step.Params.GetValueOrDefault("min", step.Params.GetValueOrDefault("sector",
                step.Params.GetValueOrDefault("mode", step.Params.GetValueOrDefault("keyword",
                    step.Params.GetValueOrDefault("key", string.Empty)))));
            ParamB = step.Params.GetValueOrDefault("max", step.Params.GetValueOrDefault("desc", string.Empty));
        }
        finally
        {
            _loadingSelection = false;
        }
    }

    private void ApplyParameters()
    {
        if (_loadingSelection || SelectedNode is null)
            return;
        if (!_steps.TryGetValue(SelectedNode.Id, out var step))
            return;

        step.Params = SelectedStepKind switch
        {
            "sector" => new() { ["sector"] = ParamA.Trim() },
            "price" or "change" or "pe" or "cap" or "rsi" => new()
            {
                ["min"] = ParamA.Trim(),
                ["max"] = ParamB.Trim()
            },
            "turnover" => new() { ["min"] = ParamA.Trim() },
            "volume" => new() { ["min"] = ParamA.Trim() },
            "ma" => new() { ["mode"] = ParamA.Trim().ToLowerInvariant() },
            "keyword" => new() { ["keyword"] = ParamA.Trim() },
            "sort" => new() { ["key"] = ParamA.Trim(), ["desc"] = ParamB.Trim() },
            _ => step.Params
        };

        step.Description = Describe(step);
        SelectedNode.Description = step.Description;
        IsDirty = true;
    }

    // ---------------- AI 策略载入 ----------------

    /// <summary>把 AI / 本地规则生成的步骤装进画布，并作为一条新策略保存。</summary>
    public async Task ApplyPlanAsync(AiStrategyPlan plan)
    {
        var steps = plan.Steps.Select(step => new StrategyStep
        {
            Id = Guid.NewGuid().ToString("N"),
            Kind = step.Kind,
            Title = step.Title,
            Description = step.Description,
            Params = new Dictionary<string, string>(step.Params)
        }).ToList();

        for (var i = 0; i < steps.Count - 1; i++)
            steps[i].Next = steps[i + 1].Id;

        var graph = new StrategyGraphDto { Steps = steps };
        var record = new StrategyRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = string.IsNullOrWhiteSpace(plan.Name) ? "AI 策略" : plan.Name,
            Description = plan.Summary,
            GraphJson = JsonSerializer.Serialize(graph, Json.StrategyGraphDto!),
            StepsJson = JsonSerializer.Serialize(steps, Json.ListStrategyStep!)
        };

        await _database.UpsertStrategyAsync(record).ConfigureAwait(true);
        await LoadListAsync().ConfigureAwait(true);
        StrategyId = record.Id;
        SelectedStrategy = Strategies.FirstOrDefault(s => s.Id == record.Id);
        ApplyGraph(record, graph);
        StatusText = $"已载入「{record.Name}」，可直接运行或继续修改。";
    }

    // ---------------- 保存 / 加载 ----------------

    [RelayCommand]
    private async Task SaveAsync()
    {
        try
        {
            IsBusy = true;
            SyncStepsFromGraph();
            var graph = new StrategyGraphDto { Steps = AllSteps() };
            var record = new StrategyRecord
            {
                Id = string.IsNullOrWhiteSpace(StrategyId) ? Guid.NewGuid().ToString("N") : StrategyId,
                Name = string.IsNullOrWhiteSpace(StrategyName) ? "未命名策略" : StrategyName.Trim(),
                Description = StrategyDescription,
                GraphJson = JsonSerializer.Serialize(graph, Json.StrategyGraphDto!),
                StepsJson = JsonSerializer.Serialize(graph.Steps, Json.ListStrategyStep!)
            };
            await _database.UpsertStrategyAsync(record).ConfigureAwait(true);
            StrategyId = record.Id;
            IsDirty = false;
            await LoadListAsync().ConfigureAwait(true);
            SelectedStrategy = Strategies.FirstOrDefault(s => s.Id == StrategyId);
            StatusText = $"已保存「{record.Name}」。";
        }
        catch (Exception ex)
        {
            StatusText = $"保存失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task LoadAsync(string? id) => LoadCoreAsync(id, CancellationToken.None);

    private async Task LoadCoreAsync(string? id, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;

        var record = await _database.GetStrategyAsync(id, ct).ConfigureAwait(true);
        if (record is null)
            return;

        try
        {
            var graph = JsonSerializer.Deserialize(record.GraphJson, Json.StrategyGraphDto!);
            if (graph is null)
                return;
            ApplyGraph(record, graph);
        }
        catch (JsonException ex)
        {
            StatusText = $"策略文件损坏：{ex.Message}";
        }
    }

    [RelayCommand]
    private void New()
    {
        StrategyId = string.Empty;
        SelectedStrategy = null;
        StrategyName = "我的策略";
        StrategyDescription = "从股票池开始，逐层过滤，最后输出报告。";
        IsDirty = false;
        SeedDefaultGraph();
        StatusText = "已新建空白策略。";
    }

    [RelayCommand]
    private async Task DeleteAsync(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;

        await _database.DeleteStrategyAsync(id).ConfigureAwait(true);
        await LoadListAsync().ConfigureAwait(true);
        if (StrategyId == id)
            New();
    }

    private async Task LoadListAsync(CancellationToken ct = default)
    {
        Strategies.Clear();
        foreach (var record in await _database.ListStrategiesAsync(ct).ConfigureAwait(true))
            Strategies.Add(new StrategyRow(record));
    }

    private void ApplyGraph(StrategyRecord record, StrategyGraphDto graph)
    {
        StrategyId = record.Id;
        StrategyName = record.Name;
        StrategyDescription = record.Description;
        _steps.Clear();
        SelectedNode = null;

        Graph.Nodes.Clear();
        Graph.Edges.Clear();
        Graph.History.Clear();

        var nodes = new Dictionary<string, WorkflowNode>();
        foreach (var step in graph.Steps)
        {
            var node = new WorkflowNode(step.Id, step.Title)
            {
                Kind = step.Kind,
                Description = step.Description,
                Icon = IconFor(step.Kind),
                Appearance = step.Kind is "report" or "sort"
                    ? WorkflowNodeAppearance.Standard
                    : WorkflowNodeAppearance.Compact
            };
            if (step.X != 0 || step.Y != 0)
                node.Position = new Point(step.X, step.Y);
            Graph.Nodes.Add(node);
            nodes[step.Id] = node;
            _steps[step.Id] = step;
        }

        foreach (var step in graph.Steps)
        {
            if (string.IsNullOrWhiteSpace(step.Next))
                continue;
            if (nodes.TryGetValue(step.Id, out var from) && nodes.TryGetValue(step.Next, out var to))
                Graph.Connect(from, to);
        }

        IsDirty = false;
        OnPropertyChanged(nameof(Graph));
    }

    // ---------------- 运行 ----------------

    [RelayCommand]
    private async Task RunAsync()
    {
        if (!await _gate.WaitAsync(0).ConfigureAwait(true))
            return;

        try
        {
            IsBusy = true;
            SyncStepsFromGraph();
            var steps = AllSteps().Where(s => s.Kind is not "report").ToList();
            if (steps.Count == 0)
            {
                StatusText = "画布上还没有节点。";
                return;
            }

            foreach (var node in Graph.Nodes)
            {
                node.State = WorkflowNodeState.Pending;
                node.Result = null;
            }

            StatusText = "正在运行选股…";
            var request = new ScreenRequest { Universe = "all", Limit = 100, Steps = steps };
            var result = await _data.ScreenAsync(request, StrategyName).ConfigureAwait(true);
            _lastResult = result;
            ApplyResult(result);

            // 按画布顺序回放每个节点的结果：先 Running，再 Done。
            var orderedNodes = Graph.Nodes
                .OrderBy(n => double.IsNaN(n.Position.Y) ? 0 : n.Position.Y)
                .ThenBy(n => double.IsNaN(n.Position.X) ? 0 : n.Position.X)
                .ToList();
            foreach (var node in orderedNodes)
            {
                node.State = WorkflowNodeState.Running;
                await Task.Delay(180).ConfigureAwait(true);
                node.State = WorkflowNodeState.Done;
                node.Duration = TimeSpan.FromMilliseconds(120 + Math.Abs(node.Id.GetHashCode() % 260));
                node.Result = node.Kind switch
                {
                    "universe" => $"扫描 {result.Scanned} 只",
                    "report" => $"命中 {result.Matched} 只",
                    _ => node.Description
                };
            }

            var report = await _reports.SaveScreenAsync(result, StrategyName).ConfigureAwait(true);
            StatusText = $"运行完成，报告已生成：{report.Title}";
        }
        catch (Exception ex)
        {
            foreach (var node in Graph.Nodes)
                node.State = WorkflowNodeState.Idle;
            StatusText = $"运行失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
            _gate.Release();
        }
    }

    [RelayCommand]
    private async Task GenerateReportAsync()
    {
        if (_lastResult is null)
            return;
        try
        {
            var report = await _reports.SaveScreenAsync(_lastResult, StrategyName).ConfigureAwait(true);
            StatusText = $"报告已生成：{report.Title}";
        }
        catch (Exception ex)
        {
            StatusText = $"生成报告失败：{ex.Message}";
        }
    }

    // ---------------- 工具 ----------------

    private void SyncStepsFromGraph()
    {
        foreach (var node in Graph.Nodes)
        {
            if (!_steps.TryGetValue(node.Id, out var step))
            {
                step = CreateStep(node.Kind ?? "universe", node.Title, node.Description ?? string.Empty, node.Id);
                _steps[node.Id] = step;
            }

            step.Title = node.Title;
            step.Description = node.Description ?? string.Empty;
            step.Kind = node.Kind ?? "universe";
            if (!double.IsNaN(node.Position.X))
            {
                step.X = node.Position.X;
                step.Y = node.Position.Y;
            }

            var outgoing = Graph.OutgoingEdges(node).ToList();
            step.Next = outgoing.Count > 0 ? outgoing[0].Target.Id : null;
            step.BranchYes = outgoing.Count > 1 ? outgoing[1].Target.Id : null;
        }

        // 移除画布上已删除的节点。
        var live = Graph.Nodes.Select(n => n.Id).ToHashSet();
        foreach (var key in _steps.Keys.Where(k => !live.Contains(k)).ToList())
            _steps.Remove(key);
    }

    private List<StrategyStep> AllSteps()
        => Graph.Nodes
            .OrderBy(n => double.IsNaN(n.Position.Y) ? double.MaxValue : n.Position.Y)
            .ThenBy(n => double.IsNaN(n.Position.X) ? double.MaxValue : n.Position.X)
            .Select(n => _steps.TryGetValue(n.Id, out var step)
                ? step
                : CreateStep(n.Kind ?? "universe", n.Title, n.Description ?? string.Empty, n.Id))
            .ToList();

    private void ApplyResult(ScreenResult result)
    {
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

        RunCaption = $"命中 {result.Matched} 只 / 扫描 {result.Scanned} 只";
        SourceText = result.Source == "demo" ? "内置演示数据" : "Python 实时行情";
        HasResult = true;
    }

    private void SeedDefaultGraph()
    {
        _steps.Clear();
        Graph.Nodes.Clear();
        Graph.Edges.Clear();
        Graph.History.Clear();
        SelectedNode = null;

        var chain = new[]
        {
            ("universe", "股票池", "沪深 A 股，剔除 ST"),
            ("sector", "行业过滤", "半导体"),
            ("change", "涨跌幅", "≥ 0，≤ 9.5"),
            ("report", "输出报告", "生成选股报告")
        };

        WorkflowNode? previous = null;
        foreach (var (kind, title, description) in chain)
        {
            var id = Guid.NewGuid().ToString("N");
            var step = CreateStep(kind, title, description, id);
            step.Params = kind switch
            {
                "sector" => new() { ["sector"] = "半导体" },
                "change" => new() { ["min"] = "0", ["max"] = "9.5" },
                "rsi" => new() { ["min"] = "40", ["max"] = "75" },
                "sort" => new() { ["key"] = "change", ["desc"] = "true" },
                _ => []
            };
            step.Description = Describe(step);
            _steps[id] = step;
            var node = new WorkflowNode(id, title)
            {
                Kind = kind,
                Description = step.Description,
                Icon = IconFor(kind),
                Appearance = kind is "report" or "sort" ? WorkflowNodeAppearance.Standard : WorkflowNodeAppearance.Compact
            };
            Graph.Nodes.Add(node);
            if (previous is not null)
                Graph.Connect(previous, node);
            previous = node;
        }

        IsDirty = true;
        StatusText = "已装入示例策略：可拖动节点、连线，或从左侧添加新节点。";
    }

    private static StrategyStep CreateStep(string kind, string title, string description, string id) => new()
    {
        Id = id,
        Kind = kind,
        Title = title,
        Description = description,
        Params = DefaultParams(kind)
    };

    private static Dictionary<string, string> DefaultParams(string kind) => kind switch
    {
        "sector" => new() { ["sector"] = "半导体" },
        "price" => new() { ["min"] = "10", ["max"] = "100" },
        "change" => new() { ["min"] = "0", ["max"] = "9.5" },
        "pe" => new() { ["min"] = "0", ["max"] = "60" },
        "cap" => new() { ["min"] = "100", ["max"] = "5000" },
        "turnover" => new() { ["min"] = "2" },
        "volume" => new() { ["min"] = "1.5" },
        "rsi" => new() { ["min"] = "40", ["max"] = "75" },
        "ma" => new() { ["mode"] = "above" },
        "keyword" => new() { ["keyword"] = "" },
        "sort" => new() { ["key"] = "change", ["desc"] = "true" },
        _ => []
    };

    private static (string Title, string Description) Defaults(string kind) => kind switch
    {
        "universe" => ("股票池", "沪深 A 股，剔除 ST"),
        "sector" => ("行业过滤", "半导体"),
        "price" => ("价格区间", "10–100 元"),
        "change" => ("涨跌幅", "0–9.5%"),
        "pe" => ("市盈率", "0–60"),
        "cap" => ("市值区间", "100–5000 亿"),
        "turnover" => ("换手率", "≥ 2%"),
        "volume" => ("量比", "≥ 1.5"),
        "rsi" => ("RSI 过滤", "40–75"),
        "ma" => ("均线", "站上 20 日线"),
        "keyword" => ("关键词", "名称或代码包含"),
        "sort" => ("排序", "按涨跌幅倒序"),
        "report" => ("输出报告", "生成选股报告"),
        _ => ("新节点", "拖拽调整位置")
    };

    private static string Describe(StrategyStep step) => step.Kind switch
    {
        "sector" => step.Params.GetValueOrDefault("sector", "行业"),
        "price" => $"{Pair(step.Params.GetValueOrDefault("min"), step.Params.GetValueOrDefault("max"))} 元",
        "change" => $"{Pair(step.Params.GetValueOrDefault("min"), step.Params.GetValueOrDefault("max"))}%",
        "pe" => $"PE {Pair(step.Params.GetValueOrDefault("min"), step.Params.GetValueOrDefault("max"))}",
        "cap" => $"市值 {Pair(step.Params.GetValueOrDefault("min"), step.Params.GetValueOrDefault("max"))} 亿",
        "turnover" => $"换手率 ≥ {step.Params.GetValueOrDefault("min", "2")}%",
        "volume" => $"量比 ≥ {step.Params.GetValueOrDefault("min", "1.5")}",
        "rsi" => $"RSI {Pair(step.Params.GetValueOrDefault("min"), step.Params.GetValueOrDefault("max"))}",
        "ma" => step.Params.GetValueOrDefault("mode") == "below" ? "跌破 20 日线" : "站上 20 日线",
        "keyword" => step.Params.GetValueOrDefault("keyword", "关键词"),
        "sort" => $"按 {step.Params.GetValueOrDefault("key", "change")} 排序",
        _ => step.Description
    };

    private static string Pair(string? min, string? max) => (string.IsNullOrWhiteSpace(min), string.IsNullOrWhiteSpace(max)) switch
    {
        (true, true) => "不限",
        (false, true) => $"≥ {min}",
        (true, false) => $"≤ {max}",
        _ => $"{min}–{max}"
    };

    private static object? IconFor(string kind) => kind switch
    {
        "universe" => ArcIcons.Database,
        "sector" => ArcIcons.Layers,
        "price" => ArcIcons.Hash,
        "change" => ArcIcons.ChartLine,
        "pe" => ArcIcons.FileText,
        "cap" => ArcIcons.Box,
        "turnover" => ArcIcons.RefreshCw,
        "volume" => ArcIcons.Activity,
        "rsi" => ArcIcons.Percent,
        "ma" => ArcIcons.TrendingUp,
        "keyword" => ArcIcons.Search,
        "sort" => ArcIcons.ArrowUpDown,
        "report" => ArcIcons.FileText,
        _ => ArcIcons.Circle
    };
}
