using System.Text;
using System.Text.Json;

namespace StockNext.Data.Services;

/// <summary>
/// Tushare Pro 轻量客户端：设置页的连通性 / 积分测试直接调用 api.tushare.pro，
/// 行情抓取则由 Python 脚本（_arc_common.py）优先走 Tushare。
/// </summary>
public static class TushareClient
{
    private const string Endpoint = "https://api.tushare.pro";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>测试 token：先查交易日历，再用 daily_basic 验证 2000 积分接口是否可用。</summary>
    public static async Task<(bool Ok, string Message)> TestTokenAsync(string token, CancellationToken ct = default)
    {
        var trimmed = (token ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            return (false, "Token 为空");

        var end = DateTime.Today;
        var start = end.AddDays(-20);

        var cal = await QueryAsync(trimmed, "trade_cal",
            $"{{\"exchange\":\"SSE\",\"start_date\":\"{start:yyyyMMdd}\",\"end_date\":\"{end:yyyyMMdd}\",\"is_open\":\"1\"}}",
            "cal_date", ct).ConfigureAwait(false);
        if (!cal.Ok)
            return (false, cal.Message);

        var latest = cal.Dates.Where(d => string.CompareOrdinal(d, end.ToString("yyyyMMdd")) <= 0)
            .DefaultIfEmpty(string.Empty).Max(StringComparer.Ordinal) ?? string.Empty;
        if (latest.Length == 0)
            latest = end.ToString("yyyyMMdd");

        // daily_basic / moneyflow 等是 2000 积分接口：能返回数据说明积分档位足够。
        var basic = await QueryAsync(trimmed, "daily_basic",
            $"{{\"trade_date\":\"{latest}\"}}", "ts_code", ct, TimeSpan.FromSeconds(20)).ConfigureAwait(false);
        if (basic.Ok)
        {
            return (true,
                $"连接成功：token 有效（{cal.Dates.Count} 个交易日；daily_basic 于 {latest} 返回 {basic.Rows} 只，2000 积分接口可用）");
        }

        if (basic.Code == 0)
            return (true, $"连接成功：token 有效（trade_cal 返回 {cal.Dates.Count} 个交易日）");

        return (true,
            $"token 有效，但 daily_basic 不可用（{basic.Code}）：{basic.Message}。行情脚本会继续尝试，必要时回退 akshare。");
    }

    private sealed record QueryResult(bool Ok, int Code, string Message, int Rows, List<string> Dates);

    private static async Task<QueryResult> QueryAsync(string token, string apiName, string paramsJson,
        string field, CancellationToken ct, TimeSpan? timeout = null)
    {
        var payload = $"{{\"api_name\":\"{apiName}\",\"token\":{JsonSerializer.Serialize(token)},\"params\":{paramsJson},\"fields\":\"{field}\"}}";
        try
        {
            using var cts = timeout is null ? null : CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (cts is not null && timeout is not null)
                cts.CancelAfter(timeout.Value);

            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await Http.PostAsync(Endpoint, content, cts?.Token ?? ct).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cts?.Token ?? ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new QueryResult(false, (int)response.StatusCode, $"HTTP {(int)response.StatusCode}", 0, []);

            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var code = root.TryGetProperty("code", out var codeElement) && codeElement.TryGetInt32(out var number)
                ? number
                : -1;
            var message = root.TryGetProperty("msg", out var msgElement)
                ? msgElement.GetString() ?? string.Empty
                : string.Empty;
            if (code != 0)
                return new QueryResult(false, code, string.IsNullOrWhiteSpace(message) ? "请检查 token 与积分" : message, 0, []);

            var rows = 0;
            var dates = new List<string>();
            if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
            {
                if (data.TryGetProperty("fields", out var fields) && data.TryGetProperty("items", out var items) &&
                    items.ValueKind == JsonValueKind.Array)
                {
                    var fieldIndex = -1;
                    if (fields.ValueKind == JsonValueKind.Array)
                    {
                        var index = 0;
                        foreach (var item in fields.EnumerateArray())
                        {
                            if (string.Equals(item.GetString(), field, StringComparison.OrdinalIgnoreCase))
                            {
                                fieldIndex = index;
                                break;
                            }
                            index++;
                        }
                    }

                    rows = items.GetArrayLength();
                    if (fieldIndex >= 0)
                    {
                        foreach (var row in items.EnumerateArray())
                        {
                            if (row.ValueKind == JsonValueKind.Array && row.GetArrayLength() > fieldIndex &&
                                row[fieldIndex].ValueKind == JsonValueKind.String)
                            {
                                var value = row[fieldIndex].GetString();
                                if (!string.IsNullOrWhiteSpace(value))
                                    dates.Add(value);
                            }
                        }
                    }
                }
            }

            return new QueryResult(true, 0, message, rows, dates);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new QueryResult(false, -1, "请求超时", 0, []);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new QueryResult(false, -1, ex.Message, 0, []);
        }
    }
}
