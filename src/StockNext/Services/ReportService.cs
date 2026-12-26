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

    public async Task<ReportRecord> SaveFilingAsync(FilingAnalysis analysis, CancellationToken ct = default)
    {
        var (title, summary, markdown) = ReportBuilder.FilingReport(analysis);
        return await SaveAsync(title, summary, "filing", markdown, ct).ConfigureAwait(false);
    }

    public async Task<ReportRecord> SaveFilingYoyAsync(FilingYoyAnalysis analysis, CancellationToken ct = default)
    {
        var (title, summary, markdown) = ReportBuilder.FilingYoyReport(analysis);
        return await SaveAsync(title, summary, "filing", markdown, ct).ConfigureAwait(false);
    }

    public async Task<ReportRecord> SaveTurtleAsync(TurtleAnalysis analysis, CancellationToken ct = default)
    {
        var (title, summary, markdown) = ReportBuilder.TurtleReport(analysis);
        return await SaveAsync(title, summary, "turtle", markdown, ct).ConfigureAwait(false);
    }

    public async Task<ReportRecord> SaveProfileAsync(ProfileAnalysis analysis, CancellationToken ct = default)
    {
        var (title, summary, markdown) = ReportBuilder.ProfileReport(analysis);
        return await SaveAsync(title, summary, "profile", markdown, ct).ConfigureAwait(false);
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

    /// <summary>删除一条报告：数据库记录 + 数据目录 reports 下对应的导出文件，并通知报告页刷新。</summary>
    public async Task DeleteAsync(string id, CancellationToken ct = default)
    {
        var record = await _database.GetReportAsync(id, ct).ConfigureAwait(false);
        await _database.DeleteReportAsync(id, ct).ConfigureAwait(false);
        if (record is not null)
            DeleteExportedFile(record);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>清空全部报告：数据库全部记录 + reports 目录下所有导出的 Markdown 文件（含无主残留）。</summary>
    public async Task<int> DeleteAllAsync(CancellationToken ct = default)
    {
        var records = await _database.ListReportsAsync(ct).ConfigureAwait(false);
        var removed = await _database.DeleteAllReportsAsync(ct).ConfigureAwait(false);
        foreach (var record in records)
            DeleteExportedFile(record);

        // 清理 reports 目录里所有 .md，避免手工删库或旧版本留下孤儿文件。
        try
        {
            StoragePaths.Ensure();
            foreach (var path in Directory.EnumerateFiles(StoragePaths.Reports, "*.md"))
            {
                try
                {
                    File.Delete(path);
                }
                catch (Exception)
                {
                    // 单个文件被占用时跳过。
                }
            }
        }
        catch (Exception)
        {
            // 目录不可用时忽略，数据库记录已清空。
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return removed;
    }

    private static void DeleteExportedFile(ReportRecord record)
    {
        try
        {
            var name = Sanitize(record.Title) + "-" + record.CreatedAt.ToString("yyyyMMdd-HHmmss") + ".md";
            var path = Path.Combine(StoragePaths.Reports, name);
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception)
        {
            // 文件被占用或已手工删除时忽略；数据库记录已删。
        }
    }

    private static string Sanitize(string text)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
            builder.Append(invalid.Contains(ch) ? '-' : ch);
        return builder.ToString().Trim().TrimEnd('.');
    }
}
