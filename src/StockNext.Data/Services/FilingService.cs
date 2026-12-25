using System.Security.Cryptography;
using StockNext.Data.Models;

namespace StockNext.Data.Services;

public interface IFilingService
{
    /// <summary>解析一份本地 PDF 财报并按《手把手教你读财报》的规则评估。CPU 密集部分在线程池执行。</summary>
    Task<FilingAnalysis> AnalyzeAsync(string pdfPath, FilingSourceMeta meta, CancellationToken ct = default);
}

public sealed class FilingService : IFilingService
{
    public async Task<FilingAnalysis> AnalyzeAsync(string pdfPath, FilingSourceMeta meta, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(pdfPath))
            throw new ArgumentException("没有提供财报 PDF 路径。", nameof(pdfPath));
        var fullPath = Path.GetFullPath(pdfPath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"找不到 PDF 文件：{fullPath}", fullPath);

        var info = new FileInfo(fullPath);
        if (info.Length < 1024)
            throw new InvalidOperationException("PDF 文件过小，可能不是完整的财报文件。");

        var hash = await HashAsync(fullPath, ct).ConfigureAwait(false);

        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            PdfTextDocument document;
            try
            {
                document = PdfTextExtractor.Extract(fullPath);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new InvalidOperationException($"无法读取 PDF（文件可能已加密、损坏或不是 PDF）：{ex.Message}", ex);
            }

            if (document.FullText.Length < 200)
                throw new InvalidOperationException("PDF 中几乎没有可提取的文字（可能是扫描图片版）；请使用文字版财报 PDF。");

            var m = meta ?? new FilingSourceMeta();
            m.LocalPath = fullPath;
            m.FileHash = hash;
            if (string.IsNullOrWhiteSpace(m.Source))
                m.Source = "local";

            var analysis = FilingParser.Extract(document, m);
            analysis.PageCount = document.PageCount;
            analysis.Source.LocalPath = fullPath;
            analysis.Source.FileHash = hash;

            FilingAnalyzer.Evaluate(analysis);

            if (analysis.Statements.Count == 0)
            {
                analysis.Checks.Insert(0, new FilingCheck
                {
                    Category = "解析提示",
                    Title = "未识别到合并资产负债表 / 利润表 / 现金流量表",
                    Status = "info",
                    Detail = "PDF 里存在文字，但未按报表标题定位到三张合并报表；可能是版式特殊的公告、摘要或节选。请核对是否完整年报/季报，或改用标准版式 PDF。",
                    BookRef = "第一章第二节：财报至少要包括资产负债表、利润表、现金流量表三张表，投资者主要关心合并报表数据。"
                });
                analysis.Verdict = "需警惕";
                analysis.VerdictReason = "没有识别到三张合并报表，无法完成规则检查；请更换完整 PDF 后重试。";
                analysis.Score = 0;
                analysis.Summary = $"{analysis.StockName} {analysis.ReportTitle}：未识别到三张合并报表".Trim();
            }

            analysis.Markdown = ReportBuilder.FilingReport(analysis).Markdown;
            return analysis;
        }, ct).ConfigureAwait(false);
    }

    private static async Task<string> HashAsync(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }
}
