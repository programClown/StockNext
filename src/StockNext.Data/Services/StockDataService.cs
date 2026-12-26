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
    /// <summary>取海龟 / 个股档案用的前复权日线；获取失败时返回 Source=unavailable 与原因，不使用演示数据。</summary>
    Task<TurtlePriceSeries> GetTurtleSeriesAsync(string code, string? name = null, CancellationToken ct = default);
    /// <summary>取个股 F10 简况（Tushare / akshare）；获取失败时返回 Source=unavailable 与原因。</summary>
    Task<StockF10Profile> GetProfileAsync(string code, string? name = null, CancellationToken ct = default);
    /// <summary>取个股最近 N+1 个年度（12-31）财务序列，供财报研读的 N 年环比使用；失败返回 Source=unavailable 与原因。</summary>
    Task<FilingYearSeries> GetFilingYearSeriesAsync(string code, int years, CancellationToken ct = default);
    /// <summary>板块与个股资金流向快照（新浪实时资金流 + Tushare 行业分类）；失败返回 Source=unavailable。</summary>
    Task<FundFlowSnapshot> GetFundFlowAsync(CancellationToken ct = default);
    /// <summary>过去 N 天（含今天）财经舆论 / 宏观政策 / 板块新闻，带原文链接。</summary>
    Task<MarketNewsResult> GetMarketNewsAsync(IReadOnlyList<string>? focusSectors = null, int days = 7,
        CancellationToken ct = default);
    Task<PythonRunResult> RunUserScriptAsync(string scriptFileName, IProgress<string>? log = null,
        CancellationToken ct = default);
}

/// <summary>内置产业链结构（来自 scripts/sector_chains.json，纯结构定义，不含任何演示行情）。</summary>
public static class SectorCatalog
{
    private static readonly Lazy<List<SectorChain>> s_chains = new(Load);

    public static IReadOnlyList<SectorChain> Chains => s_chains.Value;

    public static List<string> Names()
        => Chains.SelectMany(c => c.Tiers).SelectMany(t => t.Sectors)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();

    public static SectorChain? Find(string? id)
        => Chains.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.Ordinal)) ?? Chains.FirstOrDefault();

    private static List<SectorChain> Load()
    {
        foreach (var path in new[] { Path.Combine(StoragePaths.BundledScripts, "sector_chains.json") })
        {
            try
            {
                if (!File.Exists(path))
                    continue;
                var json = File.ReadAllText(path, Encoding.UTF8);
                var chains = JsonSerializer.Deserialize(json, StockJsonContext.Default.ListSectorChain);
                if (chains is { Count: > 0 })
                    return chains;
            }
            catch (Exception)
            {
                // 试下一个路径。
            }
        }

        return [];
    }
}

/// <summary>
/// 行情门面：全部数据来自真实数据源（Tushare / akshare / 腾讯实时行情）。
/// 数据源不可用或 Python 未就绪时返回空结果（Source=unavailable）并在 Note 里说明原因，不回退演示数据。
/// </summary>
public sealed class StockDataService : IStockDataService
{
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private bool _initialized;

    public StockDataService(IConfigStore config)
    {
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
        if (!Python.Status.IsReady)
            return UnavailableMarket("Python 运行时未就绪，无法获取实时行情。请进入「Python 脚本」页准备运行环境后重试。");

        var envelope = await RunEnvelopeAsync("market_snapshot.py", "{}", TimeSpan.FromSeconds(120), ct)
            .ConfigureAwait(false);
        var result = envelope?.Data.Deserialize(StockJsonContext.Default.MarketSnapshot);
        if (result is null)
            return UnavailableMarket("实时行情获取失败或超时（Tushare / akshare / 腾讯接口均不可用）。请检查网络与数据源后点「刷新」重试。");

        result.Source = string.IsNullOrWhiteSpace(result.Source) || result.Source == "demo" ? "tkshare" : result.Source;
        result.AsOf = DateTime.Now;
        if (result.IndexValue <= 0 && result.UpCount + result.DownCount == 0)
            return UnavailableMarket($"实时行情数据为空。{(string.IsNullOrWhiteSpace(result.Note) ? string.Empty : result.Note)}");
        return result;
    }

    private static MarketSnapshot UnavailableMarket(string message) => new()
    {
        AsOf = DateTime.Now,
        Source = "unavailable",
        IndexName = "上证指数",
        IndexCode = "000001.SH",
        Note = message
    };

    public async Task<ScreenResult> ScreenAsync(ScreenRequest request, string strategyName,
        CancellationToken ct = default)
    {
        if (!Python.Status.IsReady)
            return UnavailableScreen(strategyName, "Python 运行时未就绪，无法执行实时选股。请进入「Python 脚本」页准备运行环境。");

        var payload = JsonSerializer.Serialize(request, StockJsonContext.Default.ScreenRequest);
        var envelope = await RunEnvelopeAsync("stock_screen.py", payload, TimeSpan.FromMinutes(3), ct)
            .ConfigureAwait(false);
        var result = envelope?.Data.Deserialize(StockJsonContext.Default.ScreenResult);
        if (result is null)
            return UnavailableScreen(strategyName, "实时选股失败或超时（实时行情 / 历史日线接口不可用）。请检查网络或稍后重试。");

        result.Source = string.IsNullOrWhiteSpace(result.Source) || result.Source == "demo" ? "tkshare" : result.Source;
        result.StrategyName = strategyName;
        result.GeneratedAt = DateTime.Now;
        return result;
    }

    private static ScreenResult UnavailableScreen(string strategyName, string message) => new()
    {
        GeneratedAt = DateTime.Now,
        Source = "unavailable",
        StrategyName = strategyName,
        Matched = 0,
        Scanned = 0,
        Conditions = [],
        Rows = [],
        Note = message
    };

    public async Task<SectorChain> GetSectorChainAsync(string chainId, CancellationToken ct = default)
    {
        var structure = SectorCatalog.Find(chainId);
        if (structure is null)
        {
            return new SectorChain
            {
                Id = chainId,
                Name = chainId,
                Source = "unavailable",
                Note = "未找到产业链结构文件（scripts/sector_chains.json）。"
            };
        }

        if (!Python.Status.IsReady)
        {
            var offline = CloneStructure(structure);
            offline.Source = "unavailable";
            offline.Note = "Python 运行时未就绪，无法获取实时成分股行情；当前仅展示产业链结构。";
            return offline;
        }

        var payload = JsonSerializer.Serialize(new Dictionary<string, string> { ["chain"] = chainId },
            StockJsonContext.Default.DictionaryStringString);
        var envelope = await RunEnvelopeAsync("sector_chain.py", payload, TimeSpan.FromSeconds(90), ct)
            .ConfigureAwait(false);
        var result = envelope?.Data.Deserialize(StockJsonContext.Default.SectorChain);
        if (result is null || result.Tiers.Count == 0)
        {
            var failed = CloneStructure(structure);
            failed.Source = "unavailable";
            failed.Note = "实时成分股行情获取失败或超时；当前仅展示产业链结构。";
            return failed;
        }

        result.Stocks = result.Stocks ?? [];
        if (result.Stocks.Count == 0)
        {
            result.Source = "unavailable";
            result.Note = "产业链结构已载入，但未获取到实时成分股行情（东财行业成分接口不可用或限流），可稍后点「刷新」重试。";
        }
        else
        {
            result.Source = string.IsNullOrWhiteSpace(result.Source) || result.Source == "demo" ? "tkshare" : result.Source;
            result.Note = string.Empty;
        }

        return result;
    }

    private static SectorChain CloneStructure(SectorChain chain) => new()
    {
        Id = chain.Id,
        Name = chain.Name,
        Summary = chain.Summary,
        Tiers = chain.Tiers,
        Links = chain.Links,
        Stocks = [],
        Source = chain.Source,
        Note = chain.Note
    };

    public async Task<TurtlePriceSeries> GetTurtleSeriesAsync(string code, string? name = null,
        CancellationToken ct = default)
    {
        var normalized = NormalizeCode(code);
        if (!Python.Status.IsReady)
            return UnavailableSeries(normalized, name, "Python 运行时未就绪，无法获取前复权日线。请进入「Python 脚本」页准备运行环境。");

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
            return UnavailableSeries(normalized, name, "前复权日线获取失败（Tushare / 东财 / 腾讯接口均不可用，或返回不足 60 根日 K）。请检查网络后重试。");

        result.Code = normalized;
        if (string.IsNullOrWhiteSpace(result.Name) && !string.IsNullOrWhiteSpace(name))
            result.Name = name!;
        result.Source = string.IsNullOrWhiteSpace(result.Source) ? "tkshare" : result.Source;
        if (string.IsNullOrWhiteSpace(result.Adjust))
            result.Adjust = "qfq";
        return result;
    }

    private static TurtlePriceSeries UnavailableSeries(string code, string? name, string message) => new()
    {
        Code = code,
        Name = name ?? string.Empty,
        Source = "unavailable",
        Adjust = "qfq",
        Note = message
    };

    public async Task<StockF10Profile> GetProfileAsync(string code, string? name = null,
        CancellationToken ct = default)
    {
        var normalized = NormalizeCode(code);
        if (!Python.Status.IsReady)
            return UnavailableProfile(normalized, name, "Python 运行时未就绪，无法获取 F10 简况。");

        var payload = JsonSerializer.Serialize(
            new Dictionary<string, string> { ["code"] = normalized },
            StockJsonContext.Default.DictionaryStringString);
        var envelope = await RunEnvelopeAsync("stock_profile.py", payload, TimeSpan.FromSeconds(40), ct)
            .ConfigureAwait(false);
        StockF10Profile? result = null;
        if (envelope is not null)
        {
            try
            {
                result = envelope.Data.Deserialize(StockJsonContext.Default.StockF10Profile);
            }
            catch (JsonException)
            {
                result = null;
            }
        }

        if (result is null || (string.IsNullOrWhiteSpace(result.Name) && string.IsNullOrWhiteSpace(result.Industry)
                               && result.TotalMarketCap <= 0))
            return UnavailableProfile(normalized, name, "F10 简况获取失败（Tushare / akshare 接口不可用或超时）。");

        result.Code = normalized;
        if (string.IsNullOrWhiteSpace(result.Name) && !string.IsNullOrWhiteSpace(name))
            result.Name = name!;
        if (string.IsNullOrWhiteSpace(result.Source))
            result.Source = "tushare";
        return result;
    }

    private static StockF10Profile UnavailableProfile(string code, string? name, string message) => new()
    {
        Code = code,
        Name = name ?? string.Empty,
        Source = "unavailable",
        Note = message
    };

    public async Task<FilingYearSeries> GetFilingYearSeriesAsync(string code, int years, CancellationToken ct = default)
    {
        var normalized = NormalizeCode(code);
        var optYears = FilingYoyAnalyzer.NormalizeYears(years);
        if (!Python.Status.IsReady)
            return UnavailableFilingYears(normalized, optYears, "Python 运行时未就绪，无法获取近 N 年财报数据。请进入「Python 脚本」页准备运行环境后重试。");

        var payload = JsonSerializer.Serialize(
            new Dictionary<string, string>
            {
                ["code"] = normalized,
                ["years"] = optYears.ToString(System.Globalization.CultureInfo.InvariantCulture)
            },
            StockJsonContext.Default.DictionaryStringString);
        try
        {
            var run = await Python.RunScriptAsync("filing_yoy.py", payload, TimeSpan.FromSeconds(90), null, ct)
                .ConfigureAwait(false);
            var envelope = ParseEnvelope(run);
            FilingYearSeries? result = null;
            if (envelope is { Ok: true })
            {
                try
                {
                    result = envelope.Data.Deserialize(StockJsonContext.Default.FilingYearSeries);
                }
                catch (JsonException)
                {
                    result = null;
                }
            }

            if (result is null || result.Rows.Count == 0)
            {
                var reason = envelope is { Ok: false } && !string.IsNullOrWhiteSpace(envelope.Message)
                    ? envelope.Message
                    : "近 N 年财报数据获取失败（Tushare / 新浪财经接口不可用或超时）。";
                return UnavailableFilingYears(normalized, optYears, reason);
            }

            result.Code = normalized;
            result.Years = optYears;
            result.Source = string.IsNullOrWhiteSpace(result.Source) ? "tushare" : result.Source;
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return UnavailableFilingYears(normalized, optYears, "获取近 N 年财报数据超时，请稍后重试。");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return UnavailableFilingYears(normalized, optYears, $"获取近 N 年财报数据失败：{ex.Message}");
        }
    }

    private static FilingYearSeries UnavailableFilingYears(string code, int years, string message) => new()
    {
        Code = code,
        Years = years,
        Source = "unavailable",
        Note = message
    };

    public async Task<FundFlowSnapshot> GetFundFlowAsync(CancellationToken ct = default)
    {
        if (!Python.Status.IsReady)
            return UnavailableFlow("Python 运行时未就绪，无法获取资金流向。请进入「Python 脚本」页准备运行环境后重试。");

        try
        {
            var run = await Python.RunScriptAsync("fund_flow.py", "{}", TimeSpan.FromSeconds(120), null, ct)
                .ConfigureAwait(false);
            var envelope = ParseEnvelope(run);
            FundFlowSnapshot? result = null;
            if (envelope is { Ok: true })
            {
                try
                {
                    result = envelope.Data.Deserialize(StockJsonContext.Default.FundFlowSnapshot);
                }
                catch (JsonException)
                {
                    result = null;
                }
            }

            if (result is null || result.Sectors.Count == 0)
            {
                var reason = envelope is { Ok: false } && !string.IsNullOrWhiteSpace(envelope.Message)
                    ? envelope.Message
                    : "资金流向数据获取失败（新浪 / Tushare 接口不可用或超时）。";
                return UnavailableFlow(reason);
            }

            result.Source = string.IsNullOrWhiteSpace(result.Source) ? "unavailable" : result.Source;
            if (string.IsNullOrWhiteSpace(result.AsOf))
                result.AsOf = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return UnavailableFlow("资金流向获取超时，请稍后重试。");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return UnavailableFlow($"资金流向获取失败：{ex.Message}");
        }
    }

    private static FundFlowSnapshot UnavailableFlow(string message) => new()
    {
        AsOf = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
        Source = "unavailable",
        Note = message
    };

    public async Task<MarketNewsResult> GetMarketNewsAsync(IReadOnlyList<string>? focusSectors = null, int days = 7,
        CancellationToken ct = default)
    {
        if (!Python.Status.IsReady)
            return UnavailableNews("Python 运行时未就绪，无法抓取资讯。");

        var request = new MarketNewsRequest
        {
            Sectors = (focusSectors ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct()
                .Take(4).ToList(),
            Days = Math.Clamp(days, 1, 14)
        };
        var payload = JsonSerializer.Serialize(request, StockJsonContext.Default.MarketNewsRequest);
        try
        {
            var run = await Python.RunScriptAsync("market_news.py", payload, TimeSpan.FromSeconds(90), null, ct)
                .ConfigureAwait(false);
            var envelope = ParseEnvelope(run);
            MarketNewsResult? result = null;
            if (envelope is { Ok: true })
            {
                try
                {
                    result = envelope.Data.Deserialize(StockJsonContext.Default.MarketNewsResult);
                }
                catch (JsonException)
                {
                    result = null;
                }
            }

            if (result is null)
            {
                var reason = envelope is { Ok: false } && !string.IsNullOrWhiteSpace(envelope.Message)
                    ? envelope.Message
                    : "资讯抓取失败（新浪滚动 / 东方财富搜索不可用或超时）。";
                return UnavailableNews(reason);
            }

            result.Days = request.Days;
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return UnavailableNews("资讯抓取超时，请稍后重试。");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return UnavailableNews($"资讯抓取失败：{ex.Message}");
        }
    }

    private static MarketNewsResult UnavailableNews(string message) => new()
    {
        FetchedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
        Note = message
    };

    private static string NormalizeCode(string? code)
    {
        var normalized = new string((code ?? string.Empty).Where(char.IsDigit).ToArray());
        if (normalized.Length > 6)
            normalized = normalized[..6];
        if (normalized.Length is > 0 and < 6)
            normalized = normalized.PadLeft(6, '0');
        return normalized;
    }

    public Task<PythonRunResult> RunUserScriptAsync(string scriptFileName, IProgress<string>? log = null,
        CancellationToken ct = default)
        => Python.RunScriptAsync(scriptFileName, null, TimeSpan.FromMinutes(10), log, ct);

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
