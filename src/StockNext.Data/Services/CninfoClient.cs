using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using StockNext.Data.Models;
using StockNext.Data.Serialization;
using StockNext.Storage;

namespace StockNext.Data.Services;

public sealed class CninfoStockInfo
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string OrgId { get; init; } = string.Empty;
    /// <summary>cninfo 的 column 参数：sse（沪市）/ szse（深市）/ bj（北交所）。</summary>
    public string Column { get; init; } = "sse";
    public string Plate { get; init; } = "sh";
}

public interface ICninfoClient
{
    Task<CninfoStockInfo> ResolveStockAsync(string code, CancellationToken ct = default);
    Task<List<CninfoAnnouncement>> ListReportsAsync(string code, CancellationToken ct = default);
    Task<string> DownloadAsync(CninfoAnnouncement announcement, string code, string stockName, CancellationToken ct = default);
}

/// <summary>
/// 巨潮资讯网（www.cninfo.com.cn）公告查询与下载。
/// 流程与原网站一致：topSearch 取 orgId → hisAnnouncement/query 按类别列财报 →
/// static.cninfo.com.cn 下载 PDF 原件到 数据目录\filings。
/// </summary>
public sealed class CninfoClient : ICninfoClient
{
    private const string QueryUrl = "https://www.cninfo.com.cn/new/hisAnnouncement/query";
    private const string TopSearchUrl = "https://www.cninfo.com.cn/new/information/topSearch/query";
    private const string StaticPrefix = "https://static.cninfo.com.cn/";
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36";

    private static readonly (string Category, string Label)[] ReportCategories =
    [
        ("category_ndbg_szsh", "年度报告"),
        ("category_bndbg_szsh", "半年度报告"),
        ("category_yjdbg_szsh", "第一季度报告"),
        ("category_sjdbg_szsh", "第三季度报告")
    ];

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = System.Net.DecompressionMethods.All
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "*/*");
        client.DefaultRequestHeaders.Referrer = new Uri("https://www.cninfo.com.cn/");
        return client;
    }

    public async Task<CninfoStockInfo> ResolveStockAsync(string code, CancellationToken ct = default)
    {
        code = NormalizeCode(code);
        if (code.Length != 6)
            throw new InvalidOperationException("股票代码应为 6 位数字，例如 600519。");

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["keyWord"] = code,
            ["maxNum"] = "10"
        });
        using var response = await Http.PostAsync(TopSearchUrl, form, ct).ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"巨潮资讯网股票查询失败（HTTP {(int)response.StatusCode}）。");

        List<CninfoStockHit>? hits;
        try
        {
            hits = JsonSerializer.Deserialize(json, StockJsonContext.Default.ListCninfoStockHit);
        }
        catch (JsonException)
        {
            hits = null;
        }

        var hit = hits?.FirstOrDefault(h => h.Code == code);
        if (hit is null)
            throw new InvalidOperationException($"巨潮资讯网未找到股票代码 {code}（请确认是 A 股代码）。");

        var (column, plate) = ResolveMarket(hit);
        return new CninfoStockInfo
        {
            Code = code,
            Name = string.IsNullOrWhiteSpace(hit.Name) ? code : hit.Name,
            OrgId = hit.OrgId,
            Column = column,
            Plate = plate
        };
    }

    public async Task<List<CninfoAnnouncement>> ListReportsAsync(string code, CancellationToken ct = default)
    {
        var stock = await ResolveStockAsync(code, ct).ConfigureAwait(false);
        var today = DateTime.Today;
        var range = $"2015-01-01~{today:yyyy-MM-dd}";
        var result = new List<CninfoAnnouncement>();

        // 四类定期报告分别查（cninfo 的 category 过滤对每类有效）；单类失败不拖垮整体。
        foreach (var (category, label) in ReportCategories)
        {
            var fields = new Dictionary<string, string>
            {
                ["pageNum"] = "1",
                ["pageSize"] = "30",
                ["column"] = stock.Column,
                ["tabName"] = "fulltext",
                ["plate"] = stock.Plate,
                ["stock"] = $"{stock.Code},{stock.OrgId}",
                ["searchkey"] = string.Empty,
                ["secid"] = string.Empty,
                ["category"] = category,
                ["trade"] = string.Empty,
                ["seDate"] = range,
                ["sortName"] = string.Empty,
                ["sortType"] = string.Empty,
                ["isHLtitle"] = "false"
            };
            using var form = new FormUrlEncodedContent(fields);
            using var response = await Http.PostAsync(QueryUrl, form, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                continue;
            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            CninfoQueryResponse? page;
            try
            {
                page = JsonSerializer.Deserialize(json, StockJsonContext.Default.CninfoQueryResponse);
            }
            catch (JsonException)
            {
                continue;
            }

            foreach (var raw in page?.Announcements ?? [])
            {
                if (string.IsNullOrWhiteSpace(raw.AdjunctUrl) || string.IsNullOrWhiteSpace(raw.AnnouncementTitle))
                    continue;
                // 摘要、英文版不是完整财报正文，单独标注但不混为正式报告。
                var title = CleanTitle(raw.AnnouncementTitle);
                var typeLabel = label;
                if (title.Contains("摘要", StringComparison.Ordinal))
                    typeLabel += "（摘要）";
                else if (title.Contains("英文", StringComparison.Ordinal) || title.Contains("English", StringComparison.OrdinalIgnoreCase))
                    typeLabel += "（英文版）";

                result.Add(new CninfoAnnouncement
                {
                    Title = title,
                    AdjunctUrl = raw.AdjunctUrl,
                    Date = DateTimeOffset.FromUnixTimeMilliseconds(raw.AnnouncementTime).LocalDateTime,
                    Category = category,
                    CategoryName = typeLabel,
                    StockCode = string.IsNullOrWhiteSpace(raw.SecCode) ? stock.Code : NormalizeCode(raw.SecCode),
                    StockName = string.IsNullOrWhiteSpace(raw.SecName) ? stock.Name : raw.SecName
                });
            }
        }

        return result
            .GroupBy(a => a.AdjunctUrl)
            .Select(g => g.First())
            .OrderByDescending(a => a.Date)
            .ToList();
    }

    public async Task<string> DownloadAsync(CninfoAnnouncement announcement, string code, string stockName,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(announcement.AdjunctUrl))
            throw new InvalidOperationException("公告缺少下载地址。");

        StoragePaths.Ensure();
        var url = announcement.AdjunctUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? announcement.AdjunctUrl
            : StaticPrefix + announcement.AdjunctUrl.TrimStart('/');
        var safeName = Sanitize($"{code}_{announcement.Date:yyyyMMdd}_{announcement.Title}");
        var target = Path.Combine(StoragePaths.Filings, safeName + ".pdf");

        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"下载财报失败（HTTP {(int)response.StatusCode}），请稍后重试。");

        var mediaType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
        if (mediaType.Contains("html", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("巨潮资讯网返回了网页而不是 PDF，可能公告已失效或需要验证。");

        var temp = target + ".part";
        await using (var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var output = File.Create(temp))
        {
            await input.CopyToAsync(output, ct).ConfigureAwait(false);
        }

        // 校验 PDF 文件头，避免把错误页面存成 .pdf。
        var header = new byte[5];
        await using (var probe = File.OpenRead(temp))
        {
            var read = await probe.ReadAsync(header.AsMemory(0, 5), ct).ConfigureAwait(false);
            if (read < 5 || Encoding.ASCII.GetString(header) != "%PDF-")
            {
                File.Delete(temp);
                throw new InvalidOperationException("下载内容不是有效的 PDF 文件。");
            }
        }

        File.Move(temp, target, overwrite: true);
        return target;
    }

    private static (string Column, string Plate) ResolveMarket(CninfoStockHit hit)
    {
        // topSearch 的 type 字段对不同股票并不可靠（例如 000001 也会返回 shj），
        // 以代码段和 orgId 前缀（gssh / gssz / gsbj）为准。
        var org = (hit.OrgId ?? string.Empty).ToLowerInvariant();
        if (hit.Code.StartsWith('6') || org.StartsWith("gssh", StringComparison.Ordinal))
            return ("sse", "sh");
        if (hit.Code.StartsWith('0') || hit.Code.StartsWith('2') || hit.Code.StartsWith('3') || org.StartsWith("gssz", StringComparison.Ordinal))
            return ("szse", "sz");
        if (hit.Code.StartsWith('4') || hit.Code.StartsWith('8') || hit.Code.StartsWith('9') || org.StartsWith("gsbj", StringComparison.Ordinal))
            return ("bj", "bj");
        return ("sse", "sh");
    }

    private static string NormalizeCode(string code)
    {
        var text = (code ?? string.Empty).Trim();
        var dot = text.IndexOf('.');
        if (dot > 0)
            text = text[..dot];
        var digits = new string(text.Where(char.IsDigit).ToArray());
        return digits.Length is > 0 and <= 6 ? digits.PadLeft(6, '0') : text;
    }

    private static string CleanTitle(string title)
        => Regex.Replace(title, "<[^>]+>", string.Empty).Replace("&nbsp;", " ").Trim();

    private static string Sanitize(string text)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
            builder.Append(invalid.Contains(ch) || ch is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '-' : ch);
        var result = builder.ToString().Trim().TrimEnd('.');
        if (result.Length > 120)
            result = result[..120];
        return result.Length == 0 ? "report" : result;
    }
}
