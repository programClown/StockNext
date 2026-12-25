using System.Text.Json.Serialization;
using StockNext.Storage.Models;

namespace StockNext.Storage;

/// <summary>Storage 层所有落盘 DTO 的 source-gen JSON 上下文（AOT 必需）。</summary>
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AppConfig))]
[JsonSerializable(typeof(TushareTokenRecord))]
[JsonSerializable(typeof(StrategyRecord))]
[JsonSerializable(typeof(ReportRecord))]
[JsonSerializable(typeof(RunRecord))]
[JsonSerializable(typeof(WatchItem))]
[JsonSerializable(typeof(AiIdeaRecord))]
[JsonSerializable(typeof(FilingRecord))]
[JsonSerializable(typeof(TurtleRecord))]
[JsonSerializable(typeof(List<FilingRecord>))]
[JsonSerializable(typeof(List<TurtleRecord>))]
[JsonSerializable(typeof(List<StrategyRecord>))]
[JsonSerializable(typeof(List<ReportRecord>))]
[JsonSerializable(typeof(List<RunRecord>))]
[JsonSerializable(typeof(List<WatchItem>))]
[JsonSerializable(typeof(List<AiIdeaRecord>))]
public partial class StorageJsonContext : JsonSerializerContext;
