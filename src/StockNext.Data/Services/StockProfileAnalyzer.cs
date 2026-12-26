using System.Globalization;
using StockNext.Data.Models;

namespace StockNext.Data.Services;

/// <summary>
/// 个股档案分析：F10 简况 + 历史高低点 + 连续上涨 / 下跌区间 + 横盘区间 + 低位横盘 +
/// 成交密集区（关键价位）+ 区间表现与波动指标。纯计算，输入为前复权日线与 F10 简况。
/// </summary>
public static class StockProfileAnalyzer
{
    private static readonly CultureInfo Cn = CultureInfo.GetCultureInfo("zh-CN");

    public static ProfileAnalysis Analyze(TurtlePriceSeries series, StockF10Profile profile, ProfileOptions? options = null)
    {
        var opt = Normalize(options);
        var bars = series.Bars.OrderBy(b => b.Date, StringComparer.Ordinal).ToList();
        var profileData = profile;
        profileData.Code = string.IsNullOrWhiteSpace(profileData.Code) ? series.Code : profileData.Code;
        if (string.IsNullOrWhiteSpace(profileData.Name))
            profileData.Name = series.Name;
        var notes = new List<string>();
        if (!string.IsNullOrWhiteSpace(series.Note))
            notes.Add(series.Note);
        if (profileData.Source == "unavailable" && !string.IsNullOrWhiteSpace(profileData.Note))
            notes.Add(profileData.Note);

        var analysis = new ProfileAnalysis
        {
            Code = series.Code,
            Name = string.IsNullOrWhiteSpace(series.Name) ? profileData.Name : series.Name,
            Source = string.IsNullOrWhiteSpace(series.Source) ? "unavailable" : series.Source,
            Adjust = string.IsNullOrWhiteSpace(series.Adjust) ? "qfq" : series.Adjust,
            AsOf = DateTime.Now,
            BarCount = bars.Count,
            Profile = profileData,
            Options = opt,
            Note = string.Join(" ", notes.Distinct(StringComparer.Ordinal))
        };
        analysis.Facts = BuildFacts(profileData);
        if (bars.Count == 0)
        {
            analysis.Summary = "没有可用的日线数据，无法计算走势形态。";
            analysis.Verdict = "数据不足";
            analysis.VerdictTone = "info";
            return analysis;
        }

        var closes = bars.Select(b => b.Close).ToArray();
        var lows = bars.Select(b => b.Low).ToArray();
        var highs = bars.Select(b => b.High).ToArray();
        var volumes = bars.Select(b => b.Volume).ToArray();
        var n = bars.Count;
        var last = closes[n - 1];

        analysis.FirstDate = bars[0].Date;
        analysis.LastDate = bars[n - 1].Date;
        analysis.LastClose = last;
        analysis.LastChangePct = n >= 2 && closes[n - 2] > 0 ? (last / closes[n - 2] - 1) * 100 : 0;
        // 简况里的现价 / 涨跌幅以日线最新收盘为准，保证 F10 与形态分析口径一致。
        profileData.LatestPrice = last;
        profileData.ChangePercent = Math.Round(analysis.LastChangePct, 2);
        analysis.Facts = BuildFacts(profileData);

        // ---------------- 极值 ----------------
        var lowestCloseIndex = IndexOfExtreme(closes, findMax: false);
        var highestCloseIndex = IndexOfExtreme(closes, findMax: true);
        var lowestLowIndex = IndexOfExtreme(lows, findMax: false);
        var highestHighIndex = IndexOfExtreme(highs, findMax: true);
        analysis.LowestClose = Extreme("历史最低收盘", closes[lowestCloseIndex], bars[lowestCloseIndex].Date, last);
        analysis.LowestLow = Extreme("历史最低价（盘中）", lows[lowestLowIndex], bars[lowestLowIndex].Date, last);
        analysis.HighestClose = Extreme("历史最高收盘", closes[highestCloseIndex], bars[highestCloseIndex].Date, last);
        analysis.HighestHigh = Extreme("历史最高价（盘中）", highs[highestHighIndex], bars[highestHighIndex].Date, last);

        var sortedCloses = closes.OrderBy(v => v).ToArray();
        var percentile = PercentileOf(sortedCloses, last);
        analysis.HistoricPercentile = Math.Round(percentile, 1);
        var rangeLow = lows[lowestLowIndex];
        var rangeHigh = highs[highestHighIndex];
        analysis.RangePosition = rangeHigh > rangeLow
            ? Math.Round(Math.Clamp((last - rangeLow) / (rangeHigh - rangeLow) * 100, 0, 100), 1)
            : 100;

        // ---------------- 区间表现 ----------------
        analysis.Return20Pct = ReturnOver(closes, 20);
        analysis.Return60Pct = ReturnOver(closes, 60);
        analysis.Return120Pct = ReturnOver(closes, 120);
        analysis.Return250Pct = ReturnOver(closes, 250);
        analysis.AnnualVolatilityPct = AnnualVolatility(closes);

        var maxGain = 0.0;
        var maxGainDate = bars[0].Date;
        var maxLoss = 0.0;
        var maxLossDate = bars[0].Date;
        for (var i = 1; i < n; i++)
        {
            if (closes[i - 1] <= 0)
                continue;
            var chg = (closes[i] / closes[i - 1] - 1) * 100;
            if (chg > maxGain)
            {
                maxGain = chg;
                maxGainDate = bars[i].Date;
            }

            if (chg < maxLoss)
            {
                maxLoss = chg;
                maxLossDate = bars[i].Date;
            }
        }

        analysis.MaxDailyGainPct = Math.Round(maxGain, 2);
        analysis.MaxDailyGainDate = maxGainDate;
        analysis.MaxDailyLossPct = Math.Round(maxLoss, 2);
        analysis.MaxDailyLossDate = maxLossDate;

        // 历史最大回撤：运行最高收盘 → 之后最低收盘。
        var peak = closes[0];
        var peakDate = bars[0].Date;
        var maxDrawdown = 0.0;
        var drawdownPeakDate = bars[0].Date;
        var drawdownTroughDate = bars[0].Date;
        for (var i = 0; i < n; i++)
        {
            if (closes[i] > peak)
            {
                peak = closes[i];
                peakDate = bars[i].Date;
            }

            if (peak <= 0)
                continue;
            var drawdown = (1 - closes[i] / peak) * 100;
            if (drawdown > maxDrawdown)
            {
                maxDrawdown = drawdown;
                drawdownPeakDate = peakDate;
                drawdownTroughDate = bars[i].Date;
            }
        }

        analysis.MaxDrawdownPct = Math.Round(maxDrawdown, 1);
        analysis.MaxDrawdownPeakDate = drawdownPeakDate;
        analysis.MaxDrawdownTroughDate = drawdownTroughDate;

        var window52 = Math.Min(250, n);
        analysis.Low52Week = Math.Round(lows.Skip(n - window52).Min(), 2);
        analysis.High52Week = Math.Round(highs.Skip(n - window52).Max(), 2);
        analysis.Ma20 = SimpleAverage(closes, 20);
        analysis.Ma60 = SimpleAverage(closes, 60);
        analysis.Ma120 = SimpleAverage(closes, 120);
        analysis.Ma250 = SimpleAverage(closes, 250);

        var newHighs = 0;
        for (var i = Math.Max(0, n - 250); i < n; i++)
        {
            var start = Math.Max(0, i - 249);
            var windowMax = 0.0;
            for (var k = start; k < i; k++)
                windowMax = Math.Max(windowMax, closes[k]);
            if (i >= 250 && closes[i] >= windowMax - 1e-9)
                newHighs++;
        }

        analysis.NewHighCount250 = newHighs;

        // ---------------- 连续上涨 / 下跌 ----------------
        var streaks = BuildStreaks(bars, closes, opt.StreakMinDays);
        analysis.Streaks = streaks;
        var current = CurrentStreak(closes);
        analysis.CurrentStreakKind = current.Kind;
        analysis.CurrentStreakDays = current.Days;

        // ---------------- 横盘 ----------------
        var flat = BuildFlatRanges(bars, closes, volumes, opt);
        analysis.FlatRanges = flat.Ranges;
        analysis.CurrentFlatDays = flat.CurrentDays;

        // ---------------- 低位横盘 ----------------
        analysis.LowBases = BuildLowBases(bars, closes, sortedCloses, opt);

        // ---------------- 成交密集区 ----------------
        analysis.Levels = BuildLevels(bars, highs, lows, closes, volumes, last);

        // ---------------- 近 n 年股价低位 ----------------
        analysis.YearLows = BuildYearLows(bars, closes, lows, last, opt.NearYears);

        // ---------------- 统计表 ----------------
        analysis.Stats = BuildStats(analysis);
        analysis.RecentBars = bars.Skip(Math.Max(0, n - 120)).ToList();
        analysis.HistoryBars = bars;

        // ---------------- 结论 ----------------
        (analysis.Verdict, analysis.VerdictTone) = analysis.HistoricPercentile switch
        {
            < 20 => ("历史低位", "good"),
            < 40 => ("历史偏低", "info"),
            < 60 => ("历史中位", "info"),
            < 80 => ("历史偏高", "warn"),
            _ => ("历史高位", "warn")
        };
        analysis.Summary = BuildSummary(analysis);
        return analysis;
    }

    public static ProfileOptions Normalize(ProfileOptions? options)
    {
        var source = options ?? new ProfileOptions();
        return new ProfileOptions
        {
            StreakMinDays = Math.Clamp(source.StreakMinDays <= 0 ? 3 : source.StreakMinDays, 2, 60),
            FlatMinDays = Math.Clamp(source.FlatMinDays <= 0 ? 10 : source.FlatMinDays, 3, 250),
            FlatAmplitudePct = Math.Clamp(source.FlatAmplitudePct <= 0 ? 5 : source.FlatAmplitudePct, 0.5, 30),
            LowBaseMinMonths = Math.Clamp(source.LowBaseMinMonths <= 0 ? 6 : source.LowBaseMinMonths, 1, 60),
            LowBaseAmplitudePct = Math.Clamp(source.LowBaseAmplitudePct <= 0 ? 20 : source.LowBaseAmplitudePct, 1, 80),
            LowBaseMaxPercentile = Math.Clamp(source.LowBaseMaxPercentile <= 0 ? 35 : source.LowBaseMaxPercentile, 5, 60),
            NearYears = Math.Clamp(source.NearYears <= 0 ? 3 : source.NearYears, 1, 15)
        };
    }

    private static int IndexOfExtreme(double[] values, bool findMax)
    {
        var index = 0;
        for (var i = 1; i < values.Length; i++)
        {
            if (findMax ? values[i] > values[index] : values[i] < values[index])
                index = i;
        }

        return index;
    }

    private static PriceExtreme Extreme(string label, double price, string date, double lastClose) => new()
    {
        Label = label,
        Price = Math.Round(price, 2),
        Date = date,
        FromNowPct = price > 0 ? Math.Round((lastClose / price - 1) * 100, 1) : 0
    };

    /// <summary>value 在升序数组中的分位：≤ value 的样本占比（0–100）。</summary>
    private static double PercentileOf(double[] sorted, double value)
    {
        if (sorted.Length == 0)
            return 0;
        var low = 0;
        var high = sorted.Length;
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (sorted[mid] <= value)
                low = mid + 1;
            else
                high = mid;
        }

        return low * 100.0 / sorted.Length;
    }

    private static double ReturnOver(double[] closes, int days)
    {
        if (closes.Length <= days)
            return 0;
        var start = closes[closes.Length - 1 - days];
        if (start <= 0)
            return 0;
        return Math.Round((closes[^1] / start - 1) * 100, 1);
    }

    private static double AnnualVolatility(double[] closes)
    {
        if (closes.Length < 3)
            return 0;
        var returns = new List<double>(closes.Length - 1);
        for (var i = 1; i < closes.Length; i++)
        {
            if (closes[i - 1] > 0)
                returns.Add(closes[i] / closes[i - 1] - 1);
        }

        if (returns.Count < 2)
            return 0;
        var mean = returns.Average();
        var variance = returns.Sum(r => (r - mean) * (r - mean)) / (returns.Count - 1);
        return Math.Round(Math.Sqrt(Math.Max(0, variance)) * Math.Sqrt(250) * 100, 1);
    }

    private static double SimpleAverage(double[] closes, int period)
    {
        if (closes.Length < period)
            return 0;
        var sum = 0.0;
        for (var i = closes.Length - period; i < closes.Length; i++)
            sum += closes[i];
        return Math.Round(sum / period, 2);
    }

    private static List<PriceStreak> BuildStreaks(List<PriceBar> bars, double[] closes, int minDays)
    {
        var result = new List<PriceStreak>();
        var n = closes.Length;
        var runDir = 0;
        var runStart = -1;

        void CloseRun(int endIndex, bool isCurrent)
        {
            if (runDir == 0 || runStart < 0 || runStart - 1 < 0)
                return;
            var days = endIndex - runStart + 1;
            if (days < minDays)
                return;
            var startPrice = closes[runStart - 1];
            var endPrice = closes[endIndex];
            result.Add(new PriceStreak
            {
                Kind = runDir > 0 ? "up" : "down",
                Days = days,
                StartDate = bars[runStart].Date,
                EndDate = bars[endIndex].Date,
                StartPrice = Math.Round(startPrice, 2),
                EndPrice = Math.Round(endPrice, 2),
                ChangePct = startPrice > 0 ? Math.Round((endPrice / startPrice - 1) * 100, 1) : 0,
                IsCurrent = isCurrent
            });
        }

        for (var i = 1; i < n; i++)
        {
            var diff = closes[i] - closes[i - 1];
            var dir = diff > 0 ? 1 : diff < 0 ? -1 : 0;
            if (dir == runDir && dir != 0)
                continue;

            if (runDir != 0)
                CloseRun(i - 1, false);

            if (dir == 0)
            {
                runDir = 0;
                runStart = -1;
            }
            else
            {
                runDir = dir;
                runStart = i;
            }
        }

        if (runDir != 0)
            CloseRun(n - 1, true);

        return result
            .OrderByDescending(s => s.Days)
            .ThenByDescending(s => s.EndDate, StringComparer.Ordinal)
            .ToList();
    }

    private static (string Kind, int Days) CurrentStreak(double[] closes)
    {
        var n = closes.Length;
        if (n < 2)
            return (string.Empty, 0);
        var dir = 0;
        var days = 0;
        for (var i = n - 1; i >= 1; i--)
        {
            var diff = closes[i] - closes[i - 1];
            var sign = diff > 0 ? 1 : diff < 0 ? -1 : 0;
            if (sign == 0)
                break;
            if (dir == 0)
                dir = sign;
            else if (sign != dir)
                break;
            days++;
        }

        return (dir > 0 ? "up" : dir < 0 ? "down" : string.Empty, days);
    }

    private static (List<FlatRange> Ranges, int CurrentDays) BuildFlatRanges(
        List<PriceBar> bars, double[] closes, double[] volumes, ProfileOptions opt)
    {
        var n = closes.Length;
        var maxAmp = opt.FlatAmplitudePct / 100.0;

        bool Fits(int from, int to, out double low, out double high)
        {
            low = double.MaxValue;
            high = double.MinValue;
            for (var k = from; k <= to; k++)
            {
                low = Math.Min(low, closes[k]);
                high = Math.Max(high, closes[k]);
            }

            return low > 0 && (high - low) / low <= maxAmp + 1e-12;
        }

        var candidates = new List<(int Start, int End, double Low, double High)>();
        for (var i = 0; i < n; i++)
        {
            var low = closes[i];
            var high = closes[i];
            var end = i;
            while (end + 1 < n)
            {
                var nextLow = Math.Min(low, closes[end + 1]);
                var nextHigh = Math.Max(high, closes[end + 1]);
                if (nextLow <= 0 || (nextHigh - nextLow) / nextLow > maxAmp + 1e-12)
                    break;
                low = nextLow;
                high = nextHigh;
                end++;
            }

            var days = end - i + 1;
            if (days < opt.FlatMinDays)
                continue;
            // 只保留向左无法再延伸的极大区间，避免同一段横盘被反复列出。
            if (i > 0 && Fits(i - 1, end, out _, out _))
                continue;
            candidates.Add((i, end, low, high));
        }

        // 按长度优先贪心挑选互不重叠的区间，当前仍在延续的区间优先保留。
        var selected = new List<(int Start, int End, double Low, double High)>();
        foreach (var candidate in candidates
                     .OrderByDescending(c => c.End - c.Start)
                     .ThenByDescending(c => c.End)
                     .ThenBy(c => c.Start))
        {
            if (selected.Any(s => !(candidate.End < s.Start || candidate.Start > s.End)))
                continue;
            selected.Add(candidate);
            if (selected.Count >= 40)
                break;
        }

        var ranges = selected
            .OrderByDescending(c => c.End - c.Start)
            .ThenByDescending(c => c.End)
            .Select(c =>
            {
                var avgVolume = 0.0;
                for (var k = c.Start; k <= c.End; k++)
                    avgVolume += volumes[k];
                avgVolume /= (c.End - c.Start + 1);
                return new FlatRange
                {
                    StartDate = bars[c.Start].Date,
                    EndDate = bars[c.End].Date,
                    Days = c.End - c.Start + 1,
                    Low = Math.Round(c.Low, 2),
                    High = Math.Round(c.High, 2),
                    Center = Math.Round((c.Low + c.High) / 2, 2),
                    AmplitudePct = c.Low > 0 ? Math.Round((c.High - c.Low) / c.Low * 100, 2) : 0,
                    AvgVolume = Math.Round(avgVolume, 0),
                    IsCurrent = c.End == n - 1
                };
            })
            .ToList();

        // 当前连续横盘天数：从最新一根往前数，振幅仍在阈值内的最长后缀。
        var currentDays = 1;
        if (n > 0)
        {
            var low = closes[n - 1];
            var high = closes[n - 1];
            for (var i = n - 2; i >= 0; i--)
            {
                var nextLow = Math.Min(low, closes[i]);
                var nextHigh = Math.Max(high, closes[i]);
                if (nextLow <= 0 || (nextHigh - nextLow) / nextLow > maxAmp + 1e-12)
                    break;
                low = nextLow;
                high = nextHigh;
                currentDays++;
            }
        }

        return (ranges, currentDays);
    }

    private static List<LowBaseRange> BuildLowBases(
        List<PriceBar> bars, double[] closes, double[] sortedCloses, ProfileOptions opt)
    {
        var n = closes.Length;
        var minDays = opt.LowBaseMinMonths * 20;
        var maxAmp = opt.LowBaseAmplitudePct / 100.0;
        if (n < minDays)
            return [];

        var prefix = new double[n + 1];
        for (var i = 0; i < n; i++)
            prefix[i + 1] = prefix[i] + closes[i];

        var candidates = new List<(int Start, int End, double Low, double High)>();
        for (var i = 0; i + minDays <= n; i++)
        {
            var low = closes[i];
            var high = closes[i];
            for (var j = i + 1; j < n; j++)
            {
                var nextLow = Math.Min(low, closes[j]);
                var nextHigh = Math.Max(high, closes[j]);
                if (nextLow <= 0 || (nextHigh - nextLow) / nextLow > maxAmp + 1e-12)
                    break;
                low = nextLow;
                high = nextHigh;
                var days = j - i + 1;
                if (days < minDays)
                    continue;
                var avg = (prefix[j + 1] - prefix[i]) / days;
                if (PercentileOf(sortedCloses, avg) > opt.LowBaseMaxPercentile)
                    continue;
                candidates.Add((i, j, low, high));
            }
        }

        if (candidates.Count == 0)
            return [];

        // 同一段里只保留最长的那个起点；再贪心挑互不重叠的区间。
        var bestPerStart = candidates
            .GroupBy(c => c.Start)
            .Select(g => g.OrderByDescending(c => c.End).First());
        var selected = new List<(int Start, int End, double Low, double High)>();
        foreach (var candidate in bestPerStart
                     .OrderByDescending(c => c.End - c.Start)
                     .ThenByDescending(c => c.End)
                     .ThenBy(c => c.Start))
        {
            if (selected.Any(s => !(candidate.End < s.Start || candidate.Start > s.End)))
                continue;
            selected.Add(candidate);
            if (selected.Count >= 20)
                break;
        }

        return selected
            .OrderByDescending(c => c.End - c.Start)
            .ThenByDescending(c => c.End)
            .Select(c =>
            {
                var days = c.End - c.Start + 1;
                var avg = (prefix[c.End + 1] - prefix[c.Start]) / days;
                var months = Math.Round(days / 20.44, 1);
                return new LowBaseRange
                {
                    StartDate = bars[c.Start].Date,
                    EndDate = bars[c.End].Date,
                    Days = days,
                    Months = months,
                    Low = Math.Round(c.Low, 2),
                    High = Math.Round(c.High, 2),
                    AvgPrice = Math.Round(avg, 2),
                    AmplitudePct = c.Low > 0 ? Math.Round((c.High - c.Low) / c.Low * 100, 2) : 0,
                    Percentile = Math.Round(PercentileOf(sortedCloses, avg), 1),
                    IsCurrent = c.End == n - 1
                };
            })
            .ToList();
    }

    private static List<YearLowRange> BuildYearLows(List<PriceBar> bars, double[] closes, double[] lows,
        double lastClose, int nearYears)
    {
        var result = new List<YearLowRange>();
        if (bars.Count == 0)
            return result;
        var windows = new SortedSet<int> { 1, 3, 5, nearYears };
        var lastDate = DateTime.TryParse(bars[^1].Date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : DateTime.Today;

        foreach (var years in windows)
        {
            var cutoff = lastDate.AddYears(-years).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var start = 0;
            while (start < bars.Count - 1 && string.CompareOrdinal(bars[start].Date, cutoff) < 0)
                start++;

            var lowCloseIndex = start;
            var lowPriceIndex = start;
            var highCloseIndex = start;
            for (var i = start + 1; i < bars.Count; i++)
            {
                if (closes[i] < closes[lowCloseIndex])
                    lowCloseIndex = i;
                if (lows[i] < lows[lowPriceIndex])
                    lowPriceIndex = i;
                if (closes[i] > closes[highCloseIndex])
                    highCloseIndex = i;
            }

            var count = bars.Count - start;
            var windowSorted = new double[count];
            Array.Copy(closes, start, windowSorted, 0, count);
            Array.Sort(windowSorted);
            var percentile = PercentileOf(windowSorted, lastClose);
            var lowClose = closes[lowCloseIndex];
            var highClose = closes[highCloseIndex];
            result.Add(new YearLowRange
            {
                Years = years,
                Label = $"近 {years} 年",
                StartDate = bars[start].Date,
                EndDate = bars[^1].Date,
                Bars = count,
                LowClose = Math.Round(lowClose, 2),
                LowCloseDate = bars[lowCloseIndex].Date,
                LowPrice = Math.Round(lows[lowPriceIndex], 2),
                LowPriceDate = bars[lowPriceIndex].Date,
                HighClose = Math.Round(highClose, 2),
                HighCloseDate = bars[highCloseIndex].Date,
                CurrentPercentile = Math.Round(percentile, 1),
                FromLowPct = lowClose > 0 ? Math.Round((lastClose / lowClose - 1) * 100, 1) : 0,
                FromHighPct = highClose > 0 ? Math.Round((lastClose / highClose - 1) * 100, 1) : 0,
                InLowZone = percentile <= 20
            });
        }

        return result;
    }

    private static List<PriceLevel> BuildLevels(List<PriceBar> bars, double[] highs, double[] lows,
        double[] closes, double[] volumes, double lastClose)
    {
        var min = lows.Min();
        var max = highs.Max();
        if (max <= min || max <= 0)
            return [];

        const int binCount = 24;
        var width = (max - min) / binCount;
        if (width <= 0)
            return [];
        var bins = new double[binCount];
        var totalVolume = 0.0;
        for (var i = 0; i < bars.Count; i++)
        {
            var typical = (highs[i] + lows[i] + closes[i]) / 3;
            var index = Math.Clamp((int)((typical - min) / width), 0, binCount - 1);
            var volume = volumes[i] > 0 ? volumes[i] : 1;
            bins[index] += volume;
            totalVolume += volume;
        }

        var chosen = new List<int>();
        foreach (var index in Enumerable.Range(0, binCount).OrderByDescending(i => bins[i]))
        {
            if (bins[index] <= 0)
                break;
            if (chosen.Any(c => Math.Abs(c - index) <= 1))
                continue;
            chosen.Add(index);
            if (chosen.Count >= 3)
                break;
        }

        return chosen
            .OrderBy(i => i)
            .Select(index =>
            {
                var low = min + width * index;
                var high = low + width;
                var center = (low + high) / 2;
                var position = lastClose < low ? "压力" : lastClose > high ? "支撑" : "当前区间";
                return new PriceLevel
                {
                    PriceRange = $"{low:0.00}–{high:0.00}",
                    Low = Math.Round(low, 2),
                    High = Math.Round(high, 2),
                    Center = Math.Round(center, 2),
                    VolumeSharePct = totalVolume > 0 ? Math.Round(bins[index] / totalVolume * 100, 1) : 0,
                    DistancePct = center > 0 ? Math.Round((lastClose / center - 1) * 100, 1) : 0,
                    Role = position
                };
            })
            .ToList();
    }

    private static List<ProfileFact> BuildFacts(StockF10Profile p)
    {
        var facts = new List<ProfileFact>();
        void Add(string label, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                facts.Add(new ProfileFact { Label = label, Value = value });
        }

        Add("证券简称 / 代码", $"{Dash(p.Name)} / {Dash(p.Code)}");
        Add("公司全称", p.FullName);
        Add("所属行业", p.Industry);
        Add("地区", p.Area);
        Add("市场 / 交易所", string.Join(" / ", new[] { p.Market, p.Exchange }.Where(s => !string.IsNullOrWhiteSpace(s))));
        Add("上市日期", p.ListDate);
        Add("最新价 / 涨跌幅", $"{p.LatestPrice:N2} 元" + (p.LatestPrice > 0 ? $"（{p.ChangePercent:+0.00;-0.00;0.00}%）" : string.Empty));
        Add("总市值", p.TotalMarketCap > 0 ? $"{p.TotalMarketCap:N0} 亿元" : string.Empty);
        Add("流通市值", p.FloatMarketCap > 0 ? $"{p.FloatMarketCap:N0} 亿元" : string.Empty);
        Add("总股本", p.TotalShares > 0 ? $"{p.TotalShares:0.00} 亿股" : string.Empty);
        Add("流通股本", p.FloatShares > 0 ? $"{p.FloatShares:0.00} 亿股" : string.Empty);
        Add("市盈率 TTM", p.PeTtm > 0 ? $"{p.PeTtm:0.00}" : "—");
        Add("市净率", p.Pb > 0 ? $"{p.Pb:0.00}" : "—");
        Add("换手率", p.TurnoverRate > 0 ? $"{p.TurnoverRate:0.00}%" : string.Empty);
        Add("主营业务", p.MainBusiness);
        Add("经营范围", p.BusinessScope);
        Add("公司网站", p.Website);
        Add("注册资本", p.RegCapital);
        Add("成立日期", p.SetupDate);
        Add("员工人数", p.Employees);
        Add("董事长", p.ChairMan);
        Add("总经理", p.Manager);
        Add("数据来源", p.Source switch
        {
            "tushare" => "Tushare Pro（stock_basic / daily_basic / stock_company）",
            "akshare" => "akshare（stock_individual_info_em）",
            "tkshare" => "tkshare（stock_individual_info_em）",
            "unavailable" => "F10 简况获取失败（接口不可用或超时），走势形态仍基于实时前复权日线",
            _ => "—"
        });
        if (!string.IsNullOrWhiteSpace(p.Note))
            Add("备注", p.Note);
        return facts;
    }

    private static List<ProfileStat> BuildStats(ProfileAnalysis a)
    {
        var stats = new List<ProfileStat>();
        void Add(string label, string value, string note = "") =>
            stats.Add(new ProfileStat { Label = label, Value = value, Note = note });

        Add("历史最低收盘", $"{a.LowestClose.Price:N2} 元", $"{a.LowestClose.Date} · 距今 {Signed(a.LowestClose.FromNowPct)}%");
        Add("历史最低价（盘中）", $"{a.LowestLow.Price:N2} 元", $"{a.LowestLow.Date} · 距今 {Signed(a.LowestLow.FromNowPct)}%");
        Add("历史最高收盘", $"{a.HighestClose.Price:N2} 元", $"{a.HighestClose.Date} · 距今 {Signed(a.HighestClose.FromNowPct)}%");
        Add("历史最高价（盘中）", $"{a.HighestHigh.Price:N2} 元", $"{a.HighestHigh.Date} · 距今 {Signed(a.HighestHigh.FromNowPct)}%");
        Add("当前历史分位", $"{a.HistoricPercentile:0.0}%", "最新收盘在全部历史收盘中的分位");
        Add("区间位置", $"{a.RangePosition:0.0}%", "0% = 历史最低，100% = 历史最高");
        Add("近 20 / 60 / 120 / 250 交易日", $"{Signed(a.Return20Pct)}% / {Signed(a.Return60Pct)}% / {Signed(a.Return120Pct)}% / {Signed(a.Return250Pct)}%", "阶段涨跌幅（不足则为 0）");
        Add("年化波动率", $"{a.AnnualVolatilityPct:0.0}%", "日收益标准差 × √250");
        Add("历史最大回撤", $"{a.MaxDrawdownPct:0.0}%", $"{a.MaxDrawdownPeakDate} → {a.MaxDrawdownTroughDate}");
        Add("最大单日涨幅", $"{Signed(a.MaxDailyGainPct)}%", a.MaxDailyGainDate);
        Add("最大单日跌幅", $"{Signed(a.MaxDailyLossPct)}%", a.MaxDailyLossDate);
        Add("52 周最低 / 最高", $"{a.Low52Week:N2} / {a.High52Week:N2} 元", "最近 250 个交易日盘中高低点");
        Add("均线 MA20 / 60 / 120 / 250", $"{MaText(a.Ma20)} / {MaText(a.Ma60)} / {MaText(a.Ma120)} / {MaText(a.Ma250)}", "收盘价简单移动平均");
        Add("近 250 日创新高次数", $"{a.NewHighCount250} 次", "收盘价创 250 日新高");
        Add("当前连续走势", a.CurrentStreakDays > 0
            ? $"{(a.CurrentStreakKind == "up" ? "连涨" : "连跌")} {a.CurrentStreakDays} 天"
            : "—", "按收盘价逐日比较，延续到最新交易日");
        Add("当前横盘天数", $"{a.CurrentFlatDays} 天", $"收盘价振幅 ≤ {a.Options.FlatAmplitudePct:0.##}%");
        return stats;
    }

    private static string BuildSummary(ProfileAnalysis a)
    {
        var parts = new List<string>
        {
            $"{a.Name}（{a.Code}）最新 {a.LastClose:N2} 元，历史收盘分位 {a.HistoricPercentile:0.0}%（{a.Verdict}）",
            $"历史最低收盘 {a.LowestClose.Price:N2} 元（{a.LowestClose.Date}，距今 {Signed(a.LowestClose.FromNowPct)}%）",
            $"历史最高收盘 {a.HighestClose.Price:N2} 元（{a.HighestClose.Date}，距今 {Signed(a.HighestClose.FromNowPct)}%）"
        };

        var near = a.YearLows.FirstOrDefault(y => y.Years == a.Options.NearYears);
        if (near is not null)
            parts.Add($"近 {near.Years} 年最低收盘 {near.LowClose:N2} 元（{near.LowCloseDate}），当前处于近 {near.Years} 年分位 {near.CurrentPercentile:0.0}%" +
                      $"{(near.InLowZone ? "（近 n 年低位）" : string.Empty)}、距区间最低 {Signed(near.FromLowPct)}%");

        var longestUp = a.Streaks.FirstOrDefault(s => s.Kind == "up");
        var longestDown = a.Streaks.FirstOrDefault(s => s.Kind == "down");
        if (longestUp is not null)
            parts.Add($"最长连涨 {longestUp.Days} 天（{longestUp.StartDate}～{longestUp.EndDate}，{Signed(longestUp.ChangePct)}%）");
        if (longestDown is not null)
            parts.Add($"最长连跌 {longestDown.Days} 天（{longestDown.StartDate}～{longestDown.EndDate}，{Signed(longestDown.ChangePct)}%）");

        var longestFlat = a.FlatRanges.FirstOrDefault();
        if (longestFlat is not null)
            parts.Add($"最长横盘 {longestFlat.Days} 天（振幅 {longestFlat.AmplitudePct:0.0}%，{longestFlat.StartDate}～{longestFlat.EndDate}）");

        var longestBase = a.LowBases.FirstOrDefault();
        if (longestBase is not null)
            parts.Add($"低位横盘 {longestBase.Months:0.0} 个月（{longestBase.StartDate}～{longestBase.EndDate}，区间 {longestBase.Low:N2}–{longestBase.High:N2} 元，振幅 {longestBase.AmplitudePct:0.0}%）");
        else
            parts.Add($"未发现持续 ≥ {a.Options.LowBaseMinMonths} 个月、振幅 ≤ {a.Options.LowBaseAmplitudePct:0.##}% 且均价处于历史 {a.Options.LowBaseMaxPercentile:0}% 分位以下的低位横盘区间");

        var summary = string.Join("；", parts) + "。";
        if (!string.IsNullOrWhiteSpace(a.Note))
            summary += " " + a.Note;
        return summary;
    }

    private static string Signed(double value) => value switch
    {
        > 0 => "+" + value.ToString("0.0", Cn),
        < 0 => value.ToString("0.0", Cn),
        _ => "0.0"
    };

    private static string MaText(double value) => value > 0 ? value.ToString("N2", Cn) : "—";

    private static string Dash(string value) => string.IsNullOrWhiteSpace(value) ? "—" : value;
}
