using System.Text;
using System.Text.Json;
using StockNext.Data.Models;
using StockNext.Data.Serialization;
using StockNext.Storage;

namespace StockNext.Data.Services;

public interface IStockDataService
{
    IPythonBridge Python { get; }
    Task InitializeAsync(CancellationToken ct = default);
    Task<MarketSnapshot> GetMarketAsync(CancellationToken ct = default);
    Task<ScreenResult> ScreenAsync(ScreenRequest request, string strategyName, CancellationToken ct = default);
    Task<SectorChain> GetSectorChainAsync(string chainId, CancellationToken ct = default);
    /// <summary>取海龟分析用的前复权日线；Python 未就绪或接口失败时回退内置演示日线（source=demo）。</summary>
    Task<TurtlePriceSeries> GetTurtleSeriesAsync(string code, string? name = null, CancellationToken ct = default);
    Task<PythonRunResult> RunUserScriptAsync(string scriptFileName, IProgress<string>? log = null,
        CancellationToken ct = default);
}

/// <summary>
/// 行情门面：优先走 Python + tkshare；Python 未就绪、超时或脚本报错时静默回退到
/// <see cref="DemoData"/>，界面始终有数据可看，来源在页面上明确标注。
/// </summary>
public sealed class StockDataService : IStockDataService
{
    private static readonly StockJsonContext Json = StockJsonContext.Default;
    private readonly IConfigStore _config;
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private bool _initialized;

    public StockDataService(IConfigStore config)
    {
        _config = config;
        Python = new PythonBridge(config);
    }

    public IPythonBridge Python { get; }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (_initialized)
            return;

        await _initGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_initialized)
                return;

            StoragePaths.Ensure();
            await Python.EnsureScriptsAsync(ct).ConfigureAwait(false);
            await Python.DetectAsync(ct).ConfigureAwait(false);
            _initialized = true;
        }
        finally
        {
            _initGate.Release();
        }
    }

    public async Task<MarketSnapshot> GetMarketAsync(CancellationToken ct = default)
    {
        if (!UseLiveData())
            return DemoData.Market();

        var envelope = await RunEnvelopeAsync("market_snapshot.py", "{}", TimeSpan.FromSeconds(90), ct)
            .ConfigureAwait(false);
        var result = envelope?.Data.Deserialize(StockJsonContext.Default.MarketSnapshot);
        if (result is null)
        {
            // 实时接口失败时优先展示上一次成功缓存的行情，其次才退回演示数据。
            var cached = TryLoadMarketCache();
            if (cached is not null)
                return cached;

            var fallback = DemoData.Market();
            fallback.Note = "Python 实时行情获取失败或超时，已回退内置演示数据；可在「Python 脚本」页查看诊断。";
            return fallback;
        }

        result.Source = string.IsNullOrWhiteSpace(result.Source) || result.Source == "demo" ? "tkshare" : result.Source;
        result.AsOf = DateTime.Now;
        if (result.Trend.Count == 0)
            result.Trend = DemoData.Market().Trend;
        if (result.HotSectors.Count == 0)
            result.HotSectors = DemoData.Market().HotSectors;
        await SaveMarketCacheAsync(result).ConfigureAwait(false);
        return result;
    }

    /// <summary>把最近一次成功的市场快照写到 数据目录\cache\market_snapshot.json，供断网 / 限流时回退。</summary>
    private static async Task SaveMarketCacheAsync(MarketSnapshot snapshot)
    {
        try
        {
            StoragePaths.Ensure();
            var json = JsonSerializer.Serialize(snapshot, Json.MarketSnapshot);
            var temp = StoragePaths.MarketCache + ".tmp";
            await File.WriteAllTextAsync(temp, json, new UTF8Encoding(false), CancellationToken.None)
                .ConfigureAwait(false);
            File.Move(temp, StoragePaths.MarketCache, overwrite: true);
        }
        catch (Exception)
        {
            // 缓存失败不影响本次行情展示。
        }
    }

    private static MarketSnapshot? TryLoadMarketCache()
    {
        try
        {
            if (!File.Exists(StoragePaths.MarketCache))
                return null;
            var json = File.ReadAllText(StoragePaths.MarketCache, Encoding.UTF8);
            var snapshot = JsonSerializer.Deserialize(json, StockJsonContext.Default.MarketSnapshot);
            if (snapshot is null || snapshot.IndexValue <= 0)
                return null;
            snapshot.Source = "cache";
            snapshot.Note = $"实时行情获取失败，已展示上次缓存的行情（缓存时间 {snapshot.AsOf:yyyy-MM-dd HH:mm}）。";
            return snapshot;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public async Task<ScreenResult> ScreenAsync(ScreenRequest request, string strategyName,
        CancellationToken ct = default)
    {
        if (!UseLiveData())
            return DemoData.Screen(request, strategyName);

        var payload = JsonSerializer.Serialize(request, Json.ScreenRequest);
        var envelope = await RunEnvelopeAsync("stock_screen.py", payload, TimeSpan.FromMinutes(3), ct)
            .ConfigureAwait(false);
        var result = envelope?.Data.Deserialize(StockJsonContext.Default.ScreenResult);
        if (result is null)
        {
            var fallback = DemoData.Screen(request, strategyName);
            fallback.Note = "实时选股失败或超时，本次展示内置演示数据。";
            return fallback;
        }

        result.Source = string.IsNullOrWhiteSpace(result.Source) || result.Source == "demo" ? "tkshare" : result.Source;
        result.StrategyName = strategyName;
        result.GeneratedAt = DateTime.Now;
        return result;
    }

    public async Task<SectorChain> GetSectorChainAsync(string chainId, CancellationToken ct = default)
    {
        var demo = DemoData.Chains.FirstOrDefault(c => c.Id == chainId) ?? DemoData.Chains[0];
        if (!UseLiveData())
            return demo;

        var payload = JsonSerializer.Serialize(new Dictionary<string, string> { ["chain"] = chainId },
            Json.DictionaryStringString!);
        var envelope = await RunEnvelopeAsync("sector_chain.py", payload, TimeSpan.FromSeconds(90), ct)
            .ConfigureAwait(false);
        var result = envelope?.Data.Deserialize(StockJsonContext.Default.SectorChain);
        if (result is null || result.Tiers.Count == 0)
            return demo;

        if (result.Stocks.Count == 0)
        {
            // 产业链结构来自本地 JSON，实时成分股拉取失败时补演示成分股并如实标注来源。
            result.Stocks = demo.Stocks;
            result.Source = "demo";
        }
        else
        {
            result.Source = "tkshare";
        }

        return result;
    }

    public async Task<TurtlePriceSeries> GetTurtleSeriesAsync(string code, string? name = null,
        CancellationToken ct = default)
    {
        var normalized = new string((code ?? string.Empty).Where(char.IsDigit).ToArray());
        if (normalized.Length is > 0 and < 6)
            normalized = normalized.PadLeft(6, '0');
        var fallback = DemoData.TurtleSeries(normalized, name);
        if (!UseLiveData())
            return fallback;

        var payload = JsonSerializer.Serialize(
            new Dictionary<string, string> { ["code"] = normalized, ["days"] = "1700" },
            StockJsonContext.Default.DictionaryStringString);
        var envelope = await RunEnvelopeAsync("turtle_history.py", payload, TimeSpan.FromSeconds(100), ct)
            .ConfigureAwait(false);
        TurtlePriceSeries? result = null;
        if (envelope is not null)
        {
            try
            {
                result = envelope.Data.Deserialize(StockJsonContext.Default.TurtlePriceSeries);
            }
            catch (JsonException)
            {
                result = null;
            }
        }

        if (result is null || result.Bars.Count < 60)
        {
            fallback.Note = "Python 实时日线获取失败或接口限流，已回退内置演示日线（source=demo）。";
            return fallback;
        }

        result.Code = normalized;
        if (string.IsNullOrWhiteSpace(result.Name))
            result.Name = string.IsNullOrWhiteSpace(name) ? DemoData.NameOf(normalized) : name;
        result.Source = string.IsNullOrWhiteSpace(result.Source) ? "tkshare" : result.Source;
        if (string.IsNullOrWhiteSpace(result.Adjust))
            result.Adjust = "qfq";
        return result;
    }

    public Task<PythonRunResult> RunUserScriptAsync(string scriptFileName, IProgress<string>? log = null,
        CancellationToken ct = default)
        => Python.RunScriptAsync(scriptFileName, null, TimeSpan.FromMinutes(10), log, ct);

    private bool UseLiveData()
    {
        var mode = _config.Current.DataMode;
        if (string.Equals(mode, "demo", StringComparison.OrdinalIgnoreCase))
            return false;
        return Python.Status.IsReady;
    }

    private async Task<PythonEnvelope?> RunEnvelopeAsync(string script, string payload, TimeSpan timeout,
        CancellationToken ct)
    {
        try
        {
            var run = await Python.RunScriptAsync(script, payload, timeout, null, ct).ConfigureAwait(false);
            var envelope = ParseEnvelope(run);
            return envelope is { Ok: true } ? envelope : null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static PythonEnvelope? ParseEnvelope(PythonRunResult run)
    {
        if (string.IsNullOrWhiteSpace(run.Stdout))
            return null;

        // 脚本可能先打印日志，再在最后一行输出 JSON 信封。
        var lines = run.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        for (var i = lines.Length - 1; i >= 0; i--)
        {
            var line = lines[i].Trim();
            if (!line.StartsWith('{'))
                continue;
            try
            {
                return JsonSerializer.Deserialize(line, StockJsonContext.Default.PythonEnvelope);
            }
            catch (JsonException)
            {
                // 继续向上找。
            }
        }

        return null;
    }
}
