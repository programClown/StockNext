using System.Text.Json.Serialization;
using StockNext.Data.Models;

namespace StockNext.Data.Serialization;

/// <summary>Data 层所有 JSON DTO 的 source-gen 上下文（AOT 必需）。</summary>
[JsonSourceGenerationOptions(WriteIndented = false, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(PythonEnvelope))]
[JsonSerializable(typeof(MarketSnapshot))]
[JsonSerializable(typeof(ScreenResult))]
[JsonSerializable(typeof(SectorChain))]
[JsonSerializable(typeof(ScreenRequest))]
[JsonSerializable(typeof(StrategyGraphDto))]
[JsonSerializable(typeof(StrategyStep))]
[JsonSerializable(typeof(List<StrategyStep>))]
[JsonSerializable(typeof(AiStrategyPlan))]
[JsonSerializable(typeof(ChatRequest))]
[JsonSerializable(typeof(ChatResponse))]
[JsonSerializable(typeof(ChatMessage))]
[JsonSerializable(typeof(List<ChatMessage>))]
[JsonSerializable(typeof(ResponseFormat))]
[JsonSerializable(typeof(StockQuote))]
[JsonSerializable(typeof(List<StockQuote>))]
[JsonSerializable(typeof(MarketPoint))]
[JsonSerializable(typeof(List<MarketPoint>))]
[JsonSerializable(typeof(SectorPerformance))]
[JsonSerializable(typeof(List<SectorPerformance>))]
[JsonSerializable(typeof(SectorTier))]
[JsonSerializable(typeof(List<SectorTier>))]
[JsonSerializable(typeof(SectorLink))]
[JsonSerializable(typeof(List<SectorLink>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(double[]))]
public partial class StockJsonContext : JsonSerializerContext;
