using System.Text;
using StockNext.Data.Models;
using StockNext.Data.Services;
using StockNext.Storage;
using StockNext.Storage.Models;
using StockNext.Storage.Sqlite;

namespace StockNext.Services;

/// <summary>报告生成、落库、导出；各页面生成后通过 Changed 事件通知报告页刷新。</summary>
public sealed class ReportService
{
    private readonly StockDatabase _database;

    public ReportService(StockDatabase database) => _database = database;

    public event EventHandler? Changed;

    public async Task<ReportRecord> SaveMarketAsync(MarketSnapshot snapshot, CancellationToken ct = default)
    {
        var (title, summary, markdown) = ReportBuilder.MarketReport(snapshot);
        return await SaveAsync(title, summary, "market", markdown, ct).ConfigureAwait(false);
    }

    public async Task<ReportRecord> SaveScreenAsync(ScreenResult result, string strategyName,
        CancellationToken ct = default)
    {
        var (title, summary, markdown) = ReportBuilder.ScreenReport(result, strategyName);
        return await SaveAsync(title, summary, "screen", markdown, ct).ConfigureAwait(false);
    }

    public async Task<ReportRecord> SaveSectorAsync(SectorChain chain, CancellationToken ct = default)
    {
        var (title, summary, markdown) = ReportBuilder.SectorReport(chain);
        return await SaveAsync(title, summary, "sector", markdown, ct).ConfigureAwait(false);
    }

    public async Task<ReportRecord> SaveAsync(string title, string summary, string kind, string markdown,
        CancellationToken ct = default)
    {
        var record = new ReportRecord
        {
            Title = title,
            Summary = summary,
            Kind = kind,
            Markdown = markdown,
            CreatedAt = DateTime.Now
        };
        await _database.AddReportAsync(record, ct).ConfigureAwait(false);
        _ = await ExportAsync(record, ct).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
        return record;
    }

    public async Task<string> ExportAsync(ReportRecord record, CancellationToken ct = default)
    {
        StoragePaths.Ensure();
        var name = Sanitize(record.Title) + "-" + record.CreatedAt.ToString("yyyyMMdd-HHmmss") + ".md";
        var path = Path.Combine(StoragePaths.Reports, name);
        await File.WriteAllTextAsync(path, record.Markdown, new UTF8Encoding(false), ct).ConfigureAwait(false);
        return path;
    }

    public Task<List<ReportRecord>> ListAsync(CancellationToken ct = default) => _database.ListReportsAsync(ct);

    public Task<ReportRecord?> GetAsync(string id, CancellationToken ct = default) => _database.GetReportAsync(id, ct);

    public Task DeleteAsync(string id, CancellationToken ct = default) => _database.DeleteReportAsync(id, ct);

    private static string Sanitize(string text)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
            builder.Append(invalid.Contains(ch) ? '-' : ch);
        return builder.ToString().Trim().TrimEnd('.');
    }
}
