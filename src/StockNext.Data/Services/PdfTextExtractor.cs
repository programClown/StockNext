using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace StockNext.Data.Services;

public sealed class PdfWord
{
    public string Text { get; init; } = string.Empty;
    public double Left { get; init; }
    public double Right { get; init; }
    public double Top { get; init; }
    public double Bottom { get; init; }
    public double CenterY => (Top + Bottom) / 2;
}

public sealed class PdfLine
{
    /// <summary>按阅读顺序（自上而下）的行中心 Y（PDF 坐标，自下而上，这里用降序）。</summary>
    public double Y { get; init; }
    public string Text { get; init; } = string.Empty;
}

public sealed class PdfPage
{
    public int Number { get; init; }
    /// <summary>按自上而下排序的文本行（同一行内按 X 从左到右）。</summary>
    public List<PdfLine> Lines { get; init; } = [];
    /// <summary>去掉所有空白后的整页文本，用于跨行/跨页短语检索。</summary>
    public string FlatText { get; init; } = string.Empty;
}

public sealed class PdfTextDocument
{
    public string FilePath { get; init; } = string.Empty;
    public int PageCount { get; init; }
    public List<PdfPage> Pages { get; init; } = [];
    public string FullText { get; init; } = string.Empty;
}

/// <summary>
/// 文字型 PDF 的版面还原：逐页取单词，按垂直位置聚类成行（同一行内按 X 排序），
/// 既保留表格“项目 附注 本期 上期”的行结构，也提供去空白的整本全文用于检索。
/// 扫描图片型 PDF 没有可提取文字，调用方需识别并提示用户。
/// </summary>
public static class PdfTextExtractor
{
    /// <summary>同一行的垂直容差（PDF 点）。表格单元格里数字与项目名常有 2–4 点的垂直偏移。</summary>
    private const double LineTolerance = 4.6;

    public static PdfTextDocument Extract(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"找不到 PDF 文件：{path}", path);

        using var document = PdfDocument.Open(path);
        var pages = new List<PdfPage>(document.NumberOfPages);
        var full = new System.Text.StringBuilder();

        for (var number = 1; number <= document.NumberOfPages; number++)
        {
            var page = document.GetPage(number);
            var words = new List<PdfWord>();
            foreach (var word in page.GetWords())
            {
                var text = (word.Text ?? string.Empty).Trim();
                if (text.Length == 0)
                    continue;
                var box = word.BoundingBox;
                words.Add(new PdfWord
                {
                    Text = text,
                    Left = box.Left,
                    Right = box.Right,
                    Top = box.Top,
                    Bottom = box.Bottom
                });
            }

            var lines = BuildLines(words);
            var flat = string.Concat(lines.Select(l => l.Text.Replace(" ", string.Empty)));
            pages.Add(new PdfPage { Number = number, Lines = lines, FlatText = flat });
            full.Append(flat).Append('\n');
        }

        return new PdfTextDocument
        {
            FilePath = path,
            PageCount = document.NumberOfPages,
            Pages = pages,
            FullText = full.ToString()
        };
    }

    private static List<PdfLine> BuildLines(List<PdfWord> words)
    {
        // 先按行中心 Y 从下到上（PDF 坐标 Top 更大）排列，再聚类，容忍同行的轻微基线差。
        var ordered = words.OrderBy(w => -w.CenterY).ThenBy(w => w.Left).ToList();
        var clusters = new List<(double CenterY, List<PdfWord> Words)>();

        foreach (var word in ordered)
        {
            var placed = false;
            // 只在最近的少量簇中找：行距通常 10–20 点，容差 4.6 点不会跨行。
            for (var i = clusters.Count - 1; i >= 0 && i >= clusters.Count - 8; i--)
            {
                if (Math.Abs(clusters[i].CenterY - word.CenterY) <= LineTolerance)
                {
                    var cluster = clusters[i];
                    var count = cluster.Words.Count;
                    cluster.Words.Add(word);
                    clusters[i] = ((cluster.CenterY * count + word.CenterY) / (count + 1), cluster.Words);
                    placed = true;
                    break;
                }
            }

            if (!placed)
                clusters.Add((word.CenterY, [word]));
        }

        return clusters
            .OrderByDescending(c => c.CenterY)
            .Select(c => new PdfLine
            {
                Y = c.CenterY,
                Text = string.Join(" ", c.Words.OrderBy(w => w.Left).Select(w => w.Text))
            })
            .Where(l => !string.IsNullOrWhiteSpace(l.Text))
            .ToList();
    }
}
