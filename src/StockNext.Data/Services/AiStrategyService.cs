using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using StockNext.Data.Models;
using StockNext.Data.Serialization;
using StockNext.Storage;

namespace StockNext.Data.Services;

public interface IAiStrategyService
{
    bool IsConfigured { get; }
    Task<AiStrategyPlan> GenerateAsync(string prompt, CancellationToken ct = default);
}

/// <summary>
/// 自然语言 -> 策略步骤。配置了 OpenAI 兼容接口时调用大模型，否则（或调用失败时）
/// 用本地规则解析，保证离线也能把想法变成可运行的脑图。
/// </summary>
public sealed class AiStrategyService : IAiStrategyService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(70) };
    private readonly IConfigStore _config;

    public AiStrategyService(IConfigStore config) => _config = config;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_config.Current.AiApiKey)
        && !string.IsNullOrWhiteSpace(_config.Current.AiBaseUrl);

    public async Task<AiStrategyPlan> GenerateAsync(string prompt, CancellationToken ct = default)
    {
        prompt = prompt.Trim();
        if (string.IsNullOrWhiteSpace(prompt))
            throw new ArgumentException("请先描述你的选股想法。", nameof(prompt));

        if (!IsConfigured)
        {
            var local = LocalStrategyParser.Parse(prompt);
            local.Reply = "当前未配置 AI Key，已用本地规则解析。填写 Base URL / Key 后可让大模型理解更复杂的想法。\n\n" + local.Reply;
            return local;
        }

        try
        {
            var plan = await AskModelAsync(prompt, ct).ConfigureAwait(false);
            if (plan is not null && plan.Steps.Count > 0)
            {
                Normalize(plan, prompt, "ai");
                return plan;
            }
        }
        catch (Exception ex)
        {
            var fallback = LocalStrategyParser.Parse(prompt);
            fallback.Reply = $"AI 调用失败（{ex.Message}），已用本地规则解析。\n\n" + fallback.Reply;
            return fallback;
        }

        var localPlan = LocalStrategyParser.Parse(prompt);
        localPlan.Reply = "AI 返回的策略为空，已用本地规则解析。\n\n" + localPlan.Reply;
        return localPlan;
    }

    private async Task<AiStrategyPlan?> AskModelAsync(string prompt, CancellationToken ct)
    {
        var config = _config.Current;
        var endpoint = config.AiBaseUrl.TrimEnd('/');
        if (!endpoint.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            endpoint += "/chat/completions";

        var request = new ChatRequest
        {
            Model = string.IsNullOrWhiteSpace(config.AiModel) ? "deepseek-chat" : config.AiModel,
            Temperature = 0.2,
            ResponseFormat = new ResponseFormat { Type = "json_object" },
            Messages =
            [
                new ChatMessage { Role = "system", Content = SystemPrompt },
                new ChatMessage { Role = "user", Content = prompt }
            ]
        };

        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint);
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.AiApiKey);
        message.Content = new StringContent(
            JsonSerializer.Serialize(request, StockJsonContext.Default.ChatRequest),
            Encoding.UTF8, "application/json");

        using var response = await Http.SendAsync(message, ct).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"HTTP {(int)response.StatusCode}: {Trim(body, 200)}");

        var chat = JsonSerializer.Deserialize(body, StockJsonContext.Default.ChatResponse);
        var content = chat?.Choices?.FirstOrDefault()?.Message?.Content;
        if (string.IsNullOrWhiteSpace(content))
            return null;

        var json = ExtractJson(content);
        if (json is null)
            return null;

        return JsonSerializer.Deserialize(json, StockJsonContext.Default.AiStrategyPlan);
    }

    private static string? ExtractJson(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : null;
    }

    private static string Trim(string text, int length)
        => text.Length <= length ? text : text[..length] + "…";

    private static void Normalize(AiStrategyPlan plan, string prompt, string source)
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "universe", "sector", "price", "change", "pe", "cap",
            "turnover", "volume", "rsi", "ma", "keyword", "sort", "report"
        };

        var steps = plan.Steps.Where(s => allowed.Contains(s.Kind)).ToList();
        foreach (var step in steps)
        {
            if (string.IsNullOrWhiteSpace(step.Id))
                step.Id = Guid.NewGuid().ToString("N");
            if (string.IsNullOrWhiteSpace(step.Title))
                step.Title = step.Kind;
            step.Params ??= [];
        }

        if (steps.All(s => s.Kind != "universe"))
            steps.Insert(0, new StrategyStep
            {
                Kind = "universe",
                Title = "股票池",
                Description = "沪深 A 股，剔除 ST"
            });

        if (steps.All(s => s.Kind != "report"))
            steps.Add(new StrategyStep
            {
                Kind = "report",
                Title = "输出报告",
                Description = "生成选股报告"
            });

        for (var i = 0; i < steps.Count - 1; i++)
        {
            steps[i].Next = steps[i + 1].Id;
            steps[i].X = 0;
            steps[i].Y = 0;
        }

        steps[^1].Next = null;
        plan.Steps = steps;
        plan.Source = source;
        if (string.IsNullOrWhiteSpace(plan.Name))
            plan.Name = "AI 策略";
        if (string.IsNullOrWhiteSpace(plan.Summary))
            plan.Summary = $"由「{Trim(prompt, 40)}」生成";
        if (string.IsNullOrWhiteSpace(plan.Reply))
            plan.Reply = "已根据你的描述生成策略，可在工作台继续调整节点与参数。";
    }

    private const string SystemPrompt = """
        你是 A 股选股策略助手。把用户的中文自然语言想法转换为一个可执行的漏斗策略，只输出 JSON，不要 Markdown。
        JSON 结构：
        {
          "name": "简短策略名",
          "summary": "一句话说明策略逻辑",
          "reply": "给用户的中文解释，说明为什么这样设置，并提示风险",
          "steps": [
            {"kind":"sector","title":"行业过滤","description":"半导体","params":{"sector":"半导体"}},
            {"kind":"change","title":"涨跌幅","description":"0–9.5%","params":{"min":"0","max":"9.5"}},
            {"kind":"pe","title":"市盈率","description":"0–60","params":{"min":"0","max":"60"}},
            {"kind":"cap","title":"市值","description":"100–3000 亿","params":{"min":"100","max":"3000"}},
            {"kind":"turnover","title":"换手率","description":"≥ 2%","params":{"min":"2"}},
            {"kind":"volume","title":"量比","description":"≥ 1.5","params":{"min":"1.5"}},
            {"kind":"rsi","title":"RSI","description":"40–70","params":{"min":"40","max":"70"}},
            {"kind":"ma","title":"均线","description":"站上 20 日线","params":{"mode":"above"}},
            {"kind":"price","title":"价格","description":"10–100 元","params":{"min":"10","max":"100"}},
            {"kind":"keyword","title":"关键词","description":"名称或代码","params":{"keyword":"平安"}},
            {"kind":"sort","title":"排序","description":"按涨跌幅倒序","params":{"key":"change","desc":"true"}}
          ]
        }
        规则：
        - 只允许这些 kind：sector, price, change, pe, cap, turnover, volume, rsi, ma, keyword, sort, report；不要输出 universe。
        - 每个 kind 最多一次；条件越符合用户意图越好，但不要凭空添加用户没提到的苛刻条件。
        - sector 使用 A 股常见行业名（半导体、消费电子、光伏、锂电池、人工智能、汽车整车、白酒、银行、证券、创新药、医疗器械、国防军工、有色金属、煤炭、电力等）。
        - 金额单位：市值用亿元，股价用元，涨跌幅/换手率用百分比数字。
        - ma 的 mode 只能是 above 或 below；sort 的 key 只能是 change/turnover/cap/pe/volume，desc 为 true/false。
        - 最后必须有一个 report 步骤。
        - 所有数值用字符串。
        """;
}

/// <summary>无 AI Key 时的本地规则解析：覆盖常见的行业、涨幅、估值、市值、技术指标表达。</summary>
public static class LocalStrategyParser
{
    private static readonly (string Keyword, string Sector)[] SectorSynonyms =
    [
        ("半导体", "半导体"), ("芯片", "半导体"), ("集成电路", "半导体"),
        ("消费电子", "消费电子"), ("电子", "消费电子"),
        ("人工智能", "人工智能"), ("ai", "人工智能"), ("算力", "人工智能"),
        ("通信", "通信设备"), ("光模块", "通信设备"),
        ("新能源车", "锂电池"), ("新能源", "锂电池"), ("锂电", "锂电池"), ("电池", "锂电池"),
        ("光伏", "光伏"), ("太阳能", "光伏"),
        ("白酒", "白酒"), ("消费", "食品饮料"), ("食品", "食品饮料"),
        ("医药", "创新药"), ("创新药", "创新药"), ("医疗", "医疗器械"),
        ("银行", "银行"), ("保险", "保险"), ("券商", "证券"), ("证券", "证券"),
        ("汽车", "汽车整车"), ("零部件", "汽车零部件"),
        ("军工", "国防军工"), ("国防", "国防军工"),
        ("有色", "有色金属"), ("黄金", "有色金属"), ("煤炭", "煤炭"),
        ("电力", "电力"), ("石油", "石油石化")
    ];

    public static AiStrategyPlan Parse(string prompt)
    {
        var text = prompt.ToLowerInvariant();
        var steps = new List<StrategyStep>();
        var labels = new List<string>();

        var sector = SectorSynonyms
            .Where(pair => text.Contains(pair.Keyword, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Sector)
            .FirstOrDefault();
        if (sector is not null)
        {
            steps.Add(Step("sector", "行业过滤", sector, ("sector", sector)));
            labels.Add(sector);
        }

        var changeRange = Match2(prompt, @"(?:涨跌幅|涨幅)[^0-9\-]{0,6}(-?\d+(?:\.\d+)?)\s*(?:到|至|-|~|–)\s*(-?\d+(?:\.\d+)?)");
        var changeAbove = Num(prompt, @"(?:涨跌幅|涨幅)\s*(?:大于|超过|高于|≥|>=|>)\s*(-?\d+(?:\.\d+)?)");
        var changeBelow = Num(prompt, @"(?:涨跌幅|涨幅)\s*(?:小于|低于|不超过|≤|<=|<)\s*(-?\d+(?:\.\d+)?)");
        if (changeRange is not null)
        {
            steps.Add(Step("change", "涨跌幅", $"{changeRange.Value.Min}–{changeRange.Value.Max}%",
                ("min", changeRange.Value.Min), ("max", changeRange.Value.Max)));
            labels.Add("涨跌幅");
        }
        else if (changeAbove is not null || text.Contains("上涨") || text.Contains("强势"))
        {
            var min = changeAbove ?? "0";
            steps.Add(Step("change", "涨跌幅", $">= {min}%", ("min", min)));
            labels.Add("上涨");
        }
        else if (changeBelow is not null || text.Contains("回调") || text.Contains("下跌"))
        {
            var max = changeBelow ?? "0";
            steps.Add(Step("change", "涨跌幅", $"<= {max}%", ("max", max)));
            labels.Add("回调");
        }

        var peMax = Num(prompt, @"(?:市盈率|pe)\s*(?:低于|小于|不超过|≤|<=|<)\s*(\d+(?:\.\d+)?)");
        if (peMax is not null || text.Contains("低估值") || text.Contains("低估"))
        {
            var max = peMax ?? "30";
            steps.Add(Step("pe", "市盈率", $"PE <= {max}", ("min", "0"), ("max", max)));
            labels.Add("低估值");
        }

        var capMin = Num(prompt, @"市值\s*(?:大于|超过|高于|≥|>=|>)\s*(\d+(?:\.\d+)?)")
                     ?? Num(prompt, @"市值\s*(\d+(?:\.\d+)?)\s*亿?\s*(?:以上|起)");
        var capMax = Num(prompt, @"市值\s*(?:小于|低于|不超过|≤|<=|<)\s*(\d+(?:\.\d+)?)")
                     ?? Num(prompt, @"市值\s*(\d+(?:\.\d+)?)\s*亿?\s*(?:以下|以内)");
        if (capMin is not null || capMax is not null || text.Contains("大盘股") || text.Contains("小盘股"))
        {
            var min = capMin ?? (text.Contains("大盘股") ? "500" : "100");
            var max = capMax ?? (text.Contains("小盘股") ? "100" : "5000");
            steps.Add(Step("cap", "市值", $"市值 {min}–{max} 亿", ("min", min), ("max", max)));
            labels.Add($"市值 {min}–{max} 亿");
        }

        var priceMax = Num(prompt, @"(?:股价|价格|单价)\s*(?:低于|小于|不超过|≤|<=|<)\s*(\d+(?:\.\d+)?)")
                       ?? Num(prompt, @"(?:股价|价格|单价)\s*(\d+(?:\.\d+)?)\s*元?\s*(?:以下|以内)");
        var priceMin = Num(prompt, @"(?:股价|价格|单价)\s*(?:大于|超过|高于|≥|>=|>)\s*(\d+(?:\.\d+)?)")
                       ?? Num(prompt, @"(?:股价|价格|单价)\s*(\d+(?:\.\d+)?)\s*元?\s*(?:以上|起)");
        if (priceMax is not null || priceMin is not null)
        {
            steps.Add(Step("price", "价格区间", $"价格 {(priceMin ?? string.Empty)}–{(priceMax ?? string.Empty)}",
                ("min", priceMin ?? string.Empty), ("max", priceMax ?? string.Empty)));
            labels.Add("价格区间");
        }

        var turnover = Num(prompt, @"换手率[^0-9]{0,6}(\d+(?:\.\d+)?)")
                       ?? Num(prompt, @"换手率\s*(\d+(?:\.\d+)?)\s*%\s*(?:以上|起)");
        if (turnover is not null || text.Contains("活跃"))
        {
            var min = turnover ?? "2";
            steps.Add(Step("turnover", "换手率", $"换手率 >= {min}%", ("min", min)));
            labels.Add("换手活跃");
        }

        var volume = Num(prompt, @"量比[^0-9]{0,6}(\d+(?:\.\d+)?)")
                     ?? Num(prompt, @"量比\s*(\d+(?:\.\d+)?)\s*(?:以上|起)");
        if (volume is not null || text.Contains("放量") || text.Contains("量能"))
        {
            var min = volume ?? "1.5";
            steps.Add(Step("volume", "量比", $"量比 >= {min}", ("min", min)));
            labels.Add("放量");
        }

        var rsiRange = Regex.Match(prompt, @"rsi[^0-9]{0,6}(\d+(?:\.\d+)?)\s*(?:到|至|-|~|–)\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
        var rsiMax = Num(prompt, @"rsi\s*(?:低于|小于|不超过|≤|<=|<)\s*(\d+(?:\.\d+)?)");
        var rsiMin = Num(prompt, @"rsi\s*(?:大于|超过|高于|≥|>=|>)\s*(\d+(?:\.\d+)?)");
        if (rsiRange.Success)
        {
            steps.Add(Step("rsi", "RSI", $"RSI {rsiRange.Groups[1].Value}–{rsiRange.Groups[2].Value}",
                ("min", rsiRange.Groups[1].Value), ("max", rsiRange.Groups[2].Value)));
            labels.Add("RSI 区间");
        }
        else if (rsiMin is not null || rsiMax is not null || text.Contains("超卖") || text.Contains("超买"))
        {
            var min = rsiMin ?? (text.Contains("超卖") ? "0" : "40");
            var max = rsiMax ?? (text.Contains("超买") ? "100" : "70");
            steps.Add(Step("rsi", "RSI", $"RSI {min}–{max}", ("min", min), ("max", max)));
            labels.Add("RSI 区间");
        }

        if (text.Contains("站上") || text.Contains("均线之上") || text.Contains("多头") || text.Contains("20日线"))
        {
            steps.Add(Step("ma", "均线", "站上 20 日线", ("mode", "above")));
            labels.Add("站上 20 日线");
        }
        else if (text.Contains("跌破") || text.Contains("均线之下"))
        {
            steps.Add(Step("ma", "均线", "跌破 20 日线", ("mode", "below")));
            labels.Add("跌破 20 日线");
        }

        var keyword = Regex.Match(prompt, @"(?:名称|包含|关键词)[:：]?\s*([一-龥a-zA-Z0-9]{2,8})").Groups[1].Value;
        if (string.IsNullOrWhiteSpace(keyword))
        {
            var code = Regex.Match(prompt, @"\b\d{6}\b").Value;
            if (!string.IsNullOrEmpty(code))
                keyword = code;
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            steps.Add(Step("keyword", "关键词", keyword, ("keyword", keyword)));
            labels.Add(keyword);
        }

        steps.Add(Step("sort", "排序", "按涨跌幅倒序", ("key", "change"), ("desc", "true")));
        steps.Add(new StrategyStep
        {
            Kind = "report",
            Title = "输出报告",
            Description = "生成选股报告"
        });

        for (var i = 0; i < steps.Count - 1; i++)
            steps[i].Next = steps[i + 1].Id;

        var name = labels.Count == 0 ? "全市场观察" : string.Join(" · ", labels.Take(3));
        return new AiStrategyPlan
        {
            Name = name,
            Summary = $"本地规则从「{Trim(prompt, 48)}」解析出 {steps.Count - 2} 个选股条件。",
            Reply = "本地规则模式：没有调用大模型，按关键词与数字生成了可运行的策略。"
                    + "你可以在工作台拖动节点、修改参数，或到设置里填写 AI Key 让模型理解更复杂的逻辑。",
            Source = "local",
            Steps = steps
        };
    }

    private static StrategyStep Step(string kind, string title, string description,
        params (string Key, string Value)[] parameters) => new()
    {
        Kind = kind,
        Title = title,
        Description = description,
        Params = parameters
            .Where(p => !string.IsNullOrWhiteSpace(p.Value))
            .ToDictionary(p => p.Key, p => p.Value)
    };

    private static string? Num(string prompt, string pattern)
    {
        var match = Regex.Match(prompt, pattern, RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static (string Min, string Max)? Match2(string prompt, string pattern)
    {
        var match = Regex.Match(prompt, pattern, RegexOptions.IgnoreCase);
        return match.Success ? (match.Groups[1].Value, match.Groups[2].Value) : null;
    }

    private static string Trim(string text, int length)
        => text.Length <= length ? text : text[..length] + "…";
}
