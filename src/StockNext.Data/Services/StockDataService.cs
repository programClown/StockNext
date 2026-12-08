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
        Python = new PythonBridge();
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
            var fallback = DemoData.Market();
            fallback.Note = "Python 实时行情获取失败或超时，已回退内置演示数据；可在「Python 脚本」页查看诊断。";
            return fallback;
        }

        result.Source = "tkshare";
        result.AsOf = DateTime.Now;
        if (result.Trend.Count == 0)
            result.Trend = DemoData.Market().Trend;
        if (result.HotSectors.Count == 0)
            result.HotSectors = DemoData.Market().HotSectors;
        return result;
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

        result.Source = "tkshare";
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
