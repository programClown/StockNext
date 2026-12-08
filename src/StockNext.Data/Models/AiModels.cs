namespace StockNext.Data.Models;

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
    public List<ChatMessage> Messages { get; set; } = [];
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
