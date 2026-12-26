using System.Text.Json.Serialization;

namespace StockNext.Data.Models;

public sealed class AiChatResult
{
    public bool Ok { get; init; }
    public string Text { get; init; } = string.Empty;
    public string Error { get; init; } = string.Empty;
}

/// <summary>AI 接口提供方：DeepSeek（OpenAI 兼容）与 CC Switch 转接的 OpenCode Go（Anthropic Messages）。</summary>
public static class AiProviders
{
    public const string DeepSeek = "deepseek";
    public const string CcSwitch = "ccswitch";

    public const string DeepSeekDisplayName = "DeepSeek API";
    public const string CcSwitchDisplayName = "CC Switch · OpenCode Go";
    public const string DeepSeekDefaultBaseUrl = "https://api.deepseek.com/v1";
    public const string DeepSeekDefaultModel = "deepseek-chat";
    public const string CcSwitchDefaultBaseUrl = "http://127.0.0.1:15721";
    public const string CcSwitchDefaultModel = "deepseek-v4.1-flash";

    public static string Normalize(string? provider)
        => string.Equals(provider?.Trim(), CcSwitch, StringComparison.OrdinalIgnoreCase) ? CcSwitch : DeepSeek;

    public static string DisplayName(string? provider)
        => Normalize(provider) == CcSwitch ? CcSwitchDisplayName : DeepSeekDisplayName;
}

/// <summary>AI（或本地规则）从自然语言生成的一套策略。</summary>
public sealed class AiStrategyPlan
{
    public string Name { get; set; } = "AI 策略";
    public string Summary { get; set; } = string.Empty;
    public string Reply { get; set; } = string.Empty;
    public string Source { get; set; } = "local";
    public List<StrategyStep> Steps { get; set; } = [];
}

public sealed class ChatMessage
{
    public string Role { get; set; } = "user";
    public string Content { get; set; } = string.Empty;
}

public sealed class ChatRequest
{
    public string Model { get; set; } = string.Empty;
    public double Temperature { get; set; } = 0.2;

    [JsonPropertyName("max_tokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxTokens { get; set; }

    public List<ChatMessage> Messages { get; set; } = [];

    [JsonPropertyName("response_format")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ResponseFormat? ResponseFormat { get; set; }
}

public sealed class ResponseFormat
{
    public string Type { get; set; } = "json_object";
}

public sealed class ChatResponse
{
    public List<ChatChoice>? Choices { get; set; }
}

public sealed class ChatChoice
{
    public ChatMessage? Message { get; set; }
}

// ---- Anthropic Messages 协议（CC Switch 本机代理 / OpenCode Go 使用） ----

public sealed class AnthropicMessage
{
    public string Role { get; set; } = "user";
    public string Content { get; set; } = string.Empty;
}

public sealed class AnthropicChatRequest
{
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("max_tokens")]
    public int MaxTokens { get; set; } = 4096;

    public double Temperature { get; set; } = 0.2;
    public string System { get; set; } = string.Empty;
    public List<AnthropicMessage> Messages { get; set; } = [];
}

public sealed class AnthropicChatResponse
{
    public List<AnthropicContentBlock>? Content { get; set; }
    public AnthropicError? Error { get; set; }
}

public sealed class AnthropicContentBlock
{
    public string Type { get; set; } = string.Empty;
    public string? Text { get; set; }
}

public sealed class AnthropicError
{
    public string Type { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}
