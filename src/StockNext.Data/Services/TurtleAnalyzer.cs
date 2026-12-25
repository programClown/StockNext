using System.Globalization;
using StockNext.Data.Models;

namespace StockNext.Data.Services;

/// <summary>
/// 《海龟交易法则》（柯蒂斯·费思）规则的机械化实现：
/// 原版法则（系统1 / 系统2、N=ATR(20)、2N 止损、0.5N 加仓、最多 4 单位、2%/6/10/12 限制、
/// 10日/20日退出、“上一次突破为盈利则等 55 日保障性突破”）、第十章六个海龟式系统的当前读数，
/// 以及只做多的历史回测与统计（R 乘数、胜率、CAGR、最大衰落、MAR）。
/// </summary>
public static class TurtleAnalyzer
{
    private const double Tick = 0.01;
    private const double RiskPctPerUnit = 1.0; // 1N 价格变动 = 账户净值的 1%

    private sealed class Series
    {
        public required PriceBar[] Bars { get; init; }
        public required double[] Open, High, Low, Close;
        public required double[] Tr, Atr;
        public int Count => Bars.Length;

        public static Series Build(IReadOnlyList<PriceBar> bars)
        {
            var arr = bars.ToArray();
            var n = arr.Length;
            var s = new Series
            {
                Bars = arr,
                Open = arr.Select(b => b.Open).ToArray(),
                High = arr.Select(b => b.High).ToArray(),
                Low = arr.Select(b => b.Low).ToArray(),
                Close = arr.Select(b => b.Close).ToArray(),
                Tr = new double[n],
                Atr = new double[n]
            };

            for (var i = 0; i < n; i++)
            {
                if (i == 0)
                {
                    s.Tr[i] = s.High[i] - s.Low[i];
                    continue;
                }

                var pdc = s.Close[i - 1];
                s.Tr[i] = Math.Max(s.High[i] - s.Low[i], Math.Max(Math.Abs(s.High[i] - pdc), Math.Abs(s.Low[i] - pdc)));
            }

            // 原版：首次 N 用 20 日真实波动幅度的简单平均；之后 N =（19 × 前一日 N + 当日 TR）÷ 20。
            const int atrPeriod = 20;
            if (n >= atrPeriod)
            {
                double sum = 0;
                for (var i = 0; i < atrPeriod; i++)
                    sum += s.Tr[i];
                s.Atr[atrPeriod - 1] = sum / atrPeriod;
                for (var i = atrPeriod; i < n; i++)
                    s.Atr[i] = (19 * s.Atr[i - 1] + s.Tr[i]) / 20;
            }

            for (var i = 0; i < n; i++)
            {
                if (i < atrPeriod - 1)
                    s.Atr[i] = double.NaN;
            }

            return s;
        }

        public double HighestHigh(int fromInclusive, int toInclusive)
        {
            var best = double.NegativeInfinity;
            for (var i = Math.Max(0, fromInclusive); i <= toInclusive && i < Count; i++)
                best = Math.Max(best, High[i]);
            return best;
        }

        public double LowestLow(int fromInclusive, int toInclusive)
        {
            var best = double.PositiveInfinity;
            for (var i = Math.Max(0, fromInclusive); i <= toInclusive && i < Count; i++)
                best = Math.Min(best, Low[i]);
            return best;
        }

        public double Sma(int index, int period)
        {
            if (index < period - 1 || index >= Count)
                return double.NaN;
            double sum = 0;
            for (var i = index - period + 1; i <= index; i++)
                sum += Close[i];
            return sum / period;
        }

        public double[] Ema(int period)
        {
            var result = new double[Count];
            Array.Fill(result, double.NaN);
            if (Count < period || period <= 0)
                return result;
            double sum = 0;
            for (var i = 0; i < period; i++)
                sum += Close[i];
            result[period - 1] = sum / period;
            var k = 2.0 / (period + 1);
            for (var i = period; i < Count; i++)
                result[i] = Close[i] * k + result[i - 1] * (1 - k);
            return result;
        }

        public double StdDev(int index, int period)
        {
            if (index < period - 1 || index >= Count)
                return double.NaN;
            double sum = 0, sumSq = 0;
            for (var i = index - period + 1; i <= index; i++)
            {
                sum += Close[i];
                sumSq += Close[i] * Close[i];
            }

            var mean = sum / period;
            var variance = Math.Max(0, sumSq / period - mean * mean);
            return Math.Sqrt(variance);
        }
    }

    private sealed class Unit
    {
        public double Entry;
        public double N;
    }

    private sealed class SimulationResult
    {
        public required TurtleBacktest Backtest { get; init; }
        public bool InPosition;
        public List<Unit> Units { get; set; } = [];
        public double Stop;
        public double EntryN;
        public bool LastWinner;
        public int EntryIndex;
    }

    public static TurtleAnalysis Analyze(TurtlePriceSeries series, double capital)
    {
        if (capital <= 0)
            capital = 1_000_000;

        var clean = (series.Bars ?? [])
            .Where(b => b.Close > 0 && b.High >= b.Low && b.High > 0 && b.Low > 0 && !string.IsNullOrWhiteSpace(b.Date))
            .GroupBy(b => b.Date)
            .Select(g => g.First())
            .OrderBy(b => b.Date, StringComparer.Ordinal)
            .ToList();
        if (clean.Count < 60)
            throw new InvalidOperationException($"日线数据不足（只有 {clean.Count} 根，至少需要 60 根）才能按海龟交易法则分析。");

        var s = Series.Build(clean);
        var n = s.Count;
        var last = n - 1;

        var atr = s.Atr[last];
        var close = s.Close[last];
        var prevClose = s.Close[last - 1];
        var changePct = prevClose > 0 ? (close / prevClose - 1) * 100 : 0;

        var result = new TurtleAnalysis
        {
            Code = series.Code,
            Name = string.IsNullOrWhiteSpace(series.Name) ? series.Code : series.Name,
            Source = series.Source,
            Adjust = series.Adjust,
            AsOf = DateTime.Now,
            Capital = capital,
            BarCount = n,
            FirstDate = s.Bars[0].Date,
            LastDate = s.Bars[last].Date,
            LastClose = Math.Round(close, 2),
            LastChangePct = Math.Round(changePct, 2),
            N = Math.Round(atr, 4),
            NPercent = close > 0 ? Math.Round(atr / close * 100, 2) : 0,
            DollarVolatility = Math.Round(atr, 4),
            UnitRisk = Math.Round(capital * RiskPctPerUnit / 100, 2)
        };

        // 头寸单位：1 单位 = 账户 1% ÷ N 股，A 股按 100 股向下取整。
        var rawShares = atr > 0 ? capital * RiskPctPerUnit / 100 / atr : 0;
        var shares = rawShares >= 100 ? (int)(Math.Floor(rawShares / 100) * 100) : 0;
        result.SharesPerUnit = shares;
        result.PositionValuePerUnit = Math.Round(shares * close, 2);
        result.SharesPerUnitText = shares > 0
            ? $"{shares:N0} 股"
            : $"不足 100 股（账户 1% = {result.UnitRisk:N0} 元 < 100 股 × N = {atr * 100:N0} 元）";

        // ---------------- 系统1 / 系统2 历史回放 ----------------
        var sim1 = Simulate(s, 20, 10, true);
        var sim2 = Simulate(s, 55, 20, false);
        result.BacktestSystem1 = sim1.Backtest;
        result.BacktestSystem2 = sim2.Backtest;

        result.System1 = BuildState(s, sim1, "system1", "系统1 · 20 日突破（短期）", 20, 10, true);
        result.System2 = BuildState(s, sim2, "system2", "系统2 · 55 日突破（长期）", 55, 20, false);

        // ---------------- 分批建仓计划 ----------------
        var planSource = result.System1.UsingBackupEntry && !result.System1.InPosition ? result.System2 : result.System1;
        result.PlanSystemName = planSource.Name;
        result.PlanBasePrice = planSource.EntryUpper;
        BuildPlan(result, atr, shares);

        // ---------------- 第十章六个系统 ----------------
        result.SixSystems = BuildSixSystems(s);

        // ---------------- 市场状态（第二章） ----------------
        var (stateName, stateDetail) = ClassifyMarket(s);
        result.MarketState = stateName;
        result.MarketStateDetail = stateDetail;

        // ---------------- 结论与规则 ----------------
        BuildVerdict(result);
        result.Rules = BuildRules();
        return result;
    }

    // ================================================================== 模拟

    private static SimulationResult Simulate(Series s, int entryPeriod, int exitPeriod, bool applySkipRule)
    {
        var n = s.Count;
        var start = Math.Max(20, Math.Max(entryPeriod, exitPeriod));

        var units = new List<Unit>();
        var trades = new List<TurtleTrade>();
        var equity = new double[n];
        Array.Fill(equity, double.NaN);

        var inPosition = false;
        var lastWinner = false;
        var stop = 0.0;
        var entryN = 0.0;
        var entryIndex = 0;
        var tradeStartEquity = 1.0;
        var tradeNo = 0;

        void ClosePosition(int index, double exitPrice, string reason)
        {
            if (!inPosition)
                return;
            var pnlPct = 0.0;
            foreach (var unit in units)
                pnlPct += RiskPctPerUnit * (exitPrice - unit.Entry) / unit.N;
            tradeStartEquity *= 1 + pnlPct / 100.0;
            tradeNo++;
            trades.Add(new TurtleTrade
            {
                No = tradeNo,
                EntryDate = s.Bars[entryIndex].Date,
                ExitDate = s.Bars[index].Date,
                EntryPrice = Math.Round(units[0].Entry, 2),
                ExitPrice = Math.Round(exitPrice, 2),
                EntryN = Math.Round(entryN, 4),
                Units = units.Count,
                PnlPct = Math.Round(pnlPct, 2),
                RMultiple = Math.Round(pnlPct / (RiskPctPerUnit * 2), 2),
                ExitReason = reason,
                HoldingDays = index - entryIndex
            });
            lastWinner = pnlPct > 0;
            inPosition = false;
            units.Clear();
            stop = 0;
        }

        void OpenPosition(int index, double fill, double nValue)
        {
            inPosition = true;
            entryN = nValue;
            entryIndex = index;
            units.Clear();
            units.Add(new Unit { Entry = fill, N = nValue });
            stop = fill - 2 * nValue;
        }

        double CurrentMark(int index)
        {
            var pnlPct = 0.0;
            foreach (var unit in units)
                pnlPct += RiskPctPerUnit * (s.Close[index] - unit.Entry) / unit.N;
            return tradeStartEquity * (1 + pnlPct / 100.0);
        }

        for (var i = start; i < n; i++)
        {
            if (inPosition)
            {
                // 1) 止损：跳空按开盘价，否则按止损价。
                if (s.Open[i] <= stop)
                {
                    ClosePosition(i, s.Open[i], "跳空跌破 2N 止损");
                }
                else if (s.Low[i] <= stop)
                {
                    ClosePosition(i, stop, "2N 止损");
                }
                else
                {
                    // 2) 退出：跌破过去 exitPeriod 日最低点。
                    var exitLevel = s.LowestLow(i - exitPeriod, i - 1);
                    if (s.Open[i] <= exitLevel)
                        ClosePosition(i, s.Open[i], $"{exitPeriod} 日突破退出");
                    else if (s.Low[i] <= exitLevel)
                        ClosePosition(i, exitLevel, $"{exitPeriod} 日突破退出");
                }

                if (inPosition)
                {
                    // 3) 加仓：每上涨 0.5N 加 1 个单位，最多 4 个单位；加仓后所有单位止损移到最新入市价 − 2N。
                    while (units.Count < 4)
                    {
                        var level = units[^1].Entry + 0.5 * entryN;
                        if (s.High[i] + 1e-9 < level)
                            break;
                        var fill = s.Open[i] > level ? s.Open[i] : level;
                        units.Add(new Unit { Entry = fill, N = entryN });
                        stop = fill - 2 * entryN;
                        // 跳空高开时下一档仍以实际成交价为基准（原文：以上一份定单的实际成交价格为基础）。
                    }

                    equity[i] = CurrentMark(i);
                }
                else
                {
                    equity[i] = tradeStartEquity;
                }
            }
            else
            {
                var effective = entryPeriod;
                if (applySkipRule && lastWinner)
                    effective = Math.Max(entryPeriod, 55); // 55 日保障性突破

                if (i >= effective)
                {
                    var upper = s.HighestHigh(i - effective, i - 1);
                    var trigger = Math.Round(upper + Tick, 2);
                    if (s.High[i] >= trigger)
                    {
                        var fill = s.Open[i] > trigger ? s.Open[i] : trigger;
                        OpenPosition(i, fill, s.Atr[i]);
                        // 有可能在一天内加满 4 个单位。
                        while (units.Count < 4)
                        {
                            var level = units[^1].Entry + 0.5 * entryN;
                            if (s.High[i] + 1e-9 < level)
                                break;
                            units.Add(new Unit { Entry = level, N = entryN });
                            stop = level - 2 * entryN;
                        }

                        equity[i] = CurrentMark(i);
                    }
                }

                if (!inPosition)
                    equity[i] = double.IsNaN(equity[i]) ? tradeStartEquity : equity[i];
            }
        }

        var backtest = BuildBacktest(s, "system1", entryPeriod == 20 ? "系统1（20 日突破 / 10 日退出）" : "系统2（55 日突破 / 20 日退出）",
            trades, equity, start, tradeStartEquity);
        return new SimulationResult
        {
            Backtest = backtest,
            InPosition = inPosition,
            Units = units,
            Stop = stop,
            EntryN = entryN,
            LastWinner = lastWinner,
            EntryIndex = entryIndex
        };
    }

    private static TurtleBacktest BuildBacktest(Series s, string key, string name, List<TurtleTrade> trades,
        double[] equity, int start, double finalEquity)
    {
        var n = s.Count;
        var wins = trades.Where(t => t.RMultiple > 0).ToList();
        var losses = trades.Where(t => t.RMultiple <= 0).ToList();
        var avgWin = wins.Count > 0 ? wins.Average(t => t.RMultiple) : 0;
        var avgLoss = losses.Count > 0 ? losses.Average(t => t.RMultiple) : 0;
        var grossWin = wins.Sum(t => t.RMultiple);
        var grossLoss = Math.Abs(losses.Sum(t => t.RMultiple));
        var expectancy = trades.Count > 0 ? trades.Average(t => t.RMultiple) : 0;

        // 最大衰落：逐日盯市权益曲线。
        double peak = 0, maxDd = 0;
        for (var i = start; i < n; i++)
        {
            var value = double.IsNaN(equity[i]) ? 1.0 : equity[i];
            if (value > peak)
                peak = value;
            if (peak > 0)
                maxDd = Math.Max(maxDd, (peak - value) / peak);
        }

        var years = Math.Max(1, n - 1 - start) / 252.0;
        var cagr = finalEquity > 0 && years > 0 ? Math.Pow(finalEquity, 1 / years) - 1 : 0;

        // 图表点数：最多约 240 个点，保留首尾。
        var step = Math.Max(1, (int)Math.Ceiling((n - start) / 240.0));
        var points = new List<TurtleEquityPoint>();
        for (var i = start; i < n; i += step)
        {
            if (!double.IsNaN(equity[i]))
                points.Add(new TurtleEquityPoint { Date = s.Bars[i].Date, Equity = Math.Round((double.IsNaN(equity[i]) ? 1 : equity[i]) * 100, 2) });
        }

        if (points.Count == 0 || points[^1].Date != s.Bars[n - 1].Date)
            points.Add(new TurtleEquityPoint { Date = s.Bars[n - 1].Date, Equity = Math.Round((double.IsNaN(equity[n - 1]) ? 1 : equity[n - 1]) * 100, 2) });

        var recent = trades.Count <= 30 ? trades.ToList() : trades.Skip(trades.Count - 30).ToList();

        return new TurtleBacktest
        {
            Key = key,
            Name = name,
            Trades = trades.Count,
            Wins = wins.Count,
            Losses = losses.Count,
            WinRate = trades.Count > 0 ? Math.Round(wins.Count * 100.0 / trades.Count, 1) : 0,
            AvgWinR = Math.Round(avgWin, 2),
            AvgLossR = Math.Round(avgLoss, 2),
            PayoffRatio = avgLoss != 0 ? Math.Round(Math.Abs(avgWin / avgLoss), 2) : 0,
            ExpectancyR = Math.Round(expectancy, 2),
            ProfitFactor = grossLoss > 0 ? Math.Round(grossWin / grossLoss, 2) : 0,
            TotalReturnPct = Math.Round((finalEquity - 1) * 100, 1),
            CagrPct = Math.Round(cagr * 100, 1),
            MaxDrawdownPct = Math.Round(maxDd * 100, 1),
            MarRatio = maxDd > 0 ? Math.Round(cagr / maxDd, 2) : 0,
            AvgHoldDays = trades.Count > 0 ? Math.Round(trades.Average(t => t.HoldingDays), 1) : 0,
            FinalEquity = Math.Round(finalEquity, 4),
            StartDate = s.Bars[Math.Min(start, n - 1)].Date,
            EndDate = s.Bars[n - 1].Date,
            BarsUsed = n - start,
            RecentTrades = recent,
            Equity = points,
            Assumptions = "前复权日线；只做多；每单位 1N = 建仓时账户 1%，最多 4 单位；每 0.5N 加仓一次；2N 初始止损并随加仓上移；10/20 日反向突破退出；权益曲线以 100 为初始净值、按逐日盯市计算；不计佣金、印花税与滑点；系统1 的“上次突破盈亏”按上一笔已平仓交易是否盈利判定。"
        };
    }

    // ================================================================== 当前状态

    private static TurtleSystemState BuildState(Series s, SimulationResult sim, string key, string name,
        int entryPeriod, int exitPeriod, bool isSystem1)
    {
        var last = s.Count - 1;
        var atr = s.Atr[last];
        var close = s.Close[last];

        var state = new TurtleSystemState
        {
            Key = key,
            Name = name,
            EntryPeriod = entryPeriod,
            ExitPeriod = exitPeriod,
            EntryRule = isSystem1
                ? "价格超越过去 20 日最高点 1 个最小变动价位即买入 1 个单位；若上一次突破为盈利性突破，则忽略本次 20 日突破，改为 55 日突破（保障性突破点）。"
                : "价格超越过去 55 日最高点 1 个最小变动价位即买入 1 个单位；所有 55 日突破都有效。",
            ExitRule = isSystem1
                ? "多头：价格跌破过去 10 日最低点，所有单位一起退出；止损 2N（跌破最新入市价 − 2N）。"
                : "多头：价格跌破过去 20 日最低点，所有单位一起退出；止损 2N（跌破最新入市价 − 2N）。",
            LastBreakoutWasWinner = sim.LastWinner,
            InPosition = sim.InPosition
        };

        var useBackup = isSystem1 && !sim.InPosition && sim.LastWinner;
        var effective = useBackup ? 55 : entryPeriod;
        state.EffectiveEntryPeriod = effective;
        state.UsingBackupEntry = useBackup;

        var upper = s.HighestHigh(last - effective + 1, last);
        var lower = s.LowestLow(last - effective + 1, last);
        state.EntryUpper = Math.Round(upper + Tick, 2);
        state.EntryLower = Math.Round(lower, 2);
        state.ExitLower = Math.Round(s.LowestLow(last - exitPeriod + 1, last), 2);

        if (sim.InPosition && sim.Units.Count > 0)
        {
            state.Status = $"持有多头 {sim.Units.Count} 个单位";
            state.Units = sim.Units.Count;
            state.AvgEntry = Math.Round(sim.Units.Average(u => u.Entry), 2);
            state.UnitEntries = sim.Units.Select(u => Math.Round(u.Entry, 2)).ToList();
            state.CurrentStop = Math.Round(sim.Stop, 2);
            var nextAdd = sim.Units.Count < 4 ? sim.Units[^1].Entry + 0.5 * sim.EntryN : double.NaN;
            state.SignalText = $"按系统规则持仓中（第 {sim.EntryIndex + 1}/{s.Count} 根 K 线入市）：由止损线 {sim.Stop:N2} 与 {exitPeriod} 日退出线 {state.ExitLower:N2} 决定离场，不预测顶底。";
            state.SignalTone = "good";
            state.PositionNote = $"入市价：{string.Join(" / ", state.UnitEntries.Select(v => v.ToString("N2", CultureInfo.InvariantCulture)))}；当前统一止损 {sim.Stop:N2}" +
                                 (double.IsNaN(nextAdd) ? "；已达 4 个单位上限。" : $"；下一加仓价 {nextAdd:N2}（+0.5N），最多 4 个单位。") +
                                 $" 按最新收盘 {close:N2} 的浮动盈亏约 {FloatingPct(sim, close):0.00}%（账户口径）。";
        }
        else if (useBackup)
        {
            state.Status = "空仓 · 等待 55 日保障性突破";
            state.CurrentStop = 0;
            state.SignalText = $"上一次突破为盈利性突破：20 日突破信号被忽略，按法则改等 55 日保障性突破价 {state.EntryUpper:N2}（过去 55 日最高 {upper:N2} + 0.01）。";
            state.SignalTone = "info";
            state.PositionNote = "原文：如果一次突破因为“上次盈利突破”法则而被忽略，交易者将在 55 日突破点入市，以免错过重大趋势。";
        }
        else
        {
            state.Status = "空仓（等待突破）";
            state.CurrentStop = 0;
            var distance = close > 0 ? (state.EntryUpper / close - 1) * 100 : 0;
            state.SignalText = $"空仓：向上突破 {state.EntryUpper:N2} 时买入第 1 个单位（距最新收盘 {distance:+0.00;-0.00;0.00}%），之后每上涨 0.5N 加 1 个单位，最多 4 个单位；跌破 {state.ExitLower:N2} 为多头退出参考。";
            state.SignalTone = distance <= 1.0 ? "good" : "info";
            state.PositionNote = $"过去 {effective} 日区间：{lower:N2} ～ {upper:N2}；2N 止损参考（若按突破价入市）：{state.EntryUpper - 2 * atr:N2}。向下突破 {Math.Round(lower - Tick, 2):N2} 是原文的空头信号（A 股无法做空，仅作风险提示）。";
        }

        return state;
    }

    private static double FloatingPct(SimulationResult sim, double price)
    {
        var pct = 0.0;
        foreach (var unit in sim.Units)
            pct += RiskPctPerUnit * (price - unit.Entry) / unit.N;
        return pct;
    }

    private static void BuildPlan(TurtleAnalysis result, double atr, int shares)
    {
        var basePrice = result.PlanBasePrice;
        for (var k = 1; k <= 4; k++)
        {
            var trigger = Math.Round(basePrice + (k - 1) * 0.5 * atr, 2);
            var stopAfter = Math.Round(trigger - 2 * atr, 2);
            result.Plan.Add(new TurtlePlanRow
            {
                Unit = k,
                TriggerText = trigger.ToString("N2", CultureInfo.InvariantCulture),
                StopText = stopAfter.ToString("N2", CultureInfo.InvariantCulture),
                SharesText = shares > 0 ? $"{shares:N0} 股" : "—",
                ValueText = shares > 0 ? $"{shares * trigger:N0} 元" : "—",
                RiskText = shares > 0
                    ? $"约 {shares * 2 * atr:N0} 元（2.0%）"
                    : $"—（1% 账户 {result.UnitRisk:N0} 元 / N {atr:N2}）"
            });
        }
    }

    // ================================================================== 第十章六个系统

    private static List<TurtleSystemReading> BuildSixSystems(Series s)
    {
        var list = new List<TurtleSystemReading>();
        var last = s.Count - 1;
        var close = s.Close[last];
        var atr = s.Atr[last];
        var sma350 = s.Sma(last, 350);
        const string needLong = "数据不足：需要至少 351 根日 K 才能计算 350 日均线。";

        // 1. ATR 通道突破：350 日移动平均收盘价 ± 7ATR / − 3ATR；前收盘穿越通道顶部次日开盘做多，跌破底部做空；收盘反向穿越均线退出。
        if (double.IsNaN(sma350))
        {
            list.Add(new TurtleSystemReading { Key = "atr-channel", Name = "ATR 通道突破系统", Rule = "350 日均线 + 7ATR 为上轨、− 3ATR 为下轨；昨日收盘上穿/下穿通道则今日开盘做多/做空；收盘反向穿越 350 日均线退出。", Signal = "数据不足", Detail = needLong, Tone = "info" });
        }
        else
        {
            var upper = sma350 + 7 * atr;
            var lower = sma350 - 3 * atr;
            var prevClose = s.Close[last - 1];
            var prevSma = s.Sma(last - 1, 350);
            var upCross = !double.IsNaN(prevSma) && prevClose <= prevSma + 7 * s.Atr[last - 1] && close > upper;
            var downCross = !double.IsNaN(prevSma) && prevClose >= prevSma - 3 * s.Atr[last - 1] && close < lower;
            string signal, tone;
            if (upCross) { signal = "上穿通道上轨 → 做多信号（次日开盘）"; tone = "good"; }
            else if (downCross) { signal = "跌破通道下轨 → 做空信号（A 股仅作风险提示）"; tone = "warn"; }
            else if (close > sma350) { signal = "通道内、350 日均线上方 → 多头持有区"; tone = "good"; }
            else { signal = "通道内、350 日均线下方 → 空头 / 观望区"; tone = "info"; }

            list.Add(new TurtleSystemReading
            {
                Key = "atr-channel",
                Name = "ATR 通道突破系统",
                Rule = "350 日均线 + 7ATR 为上轨、− 3ATR 为下轨；昨日收盘上穿/下穿通道，则今日开盘做多/做空；收盘反向穿越 350 日均线退出。",
                Signal = signal, Tone = tone,
                Detail = $"350 日均线 {sma350:N2}；上轨 {upper:N2}；下轨 {lower:N2}；收盘 {close:N2}；ATR(20) {atr:N2}。"
            });
        }

        // 2. 布林格突破：350 日均线 ± 2.5 倍标准差；逻辑同上。
        if (double.IsNaN(sma350))
        {
            list.Add(new TurtleSystemReading { Key = "bollinger", Name = "布林格突破系统", Rule = "350 日均线 ± 2.5 倍标准差构成通道；收盘穿越通道则次日开盘做多/做空。", Signal = "数据不足", Detail = needLong, Tone = "info" });
        }
        else
        {
            var sd = s.StdDev(last, 350);
            var upper = sma350 + 2.5 * sd;
            var lower = sma350 - 2.5 * sd;
            string signal, tone;
            if (close > upper) { signal = "收盘站上通道上轨 → 做多信号"; tone = "good"; }
            else if (close < lower) { signal = "收盘跌破通道下轨 → 做空信号（A 股仅作风险提示）"; tone = "warn"; }
            else if (close > sma350) { signal = "通道内、均线上方 → 多头持有区"; tone = "good"; }
            else { signal = "通道内、均线下方 → 空头 / 观望区"; tone = "info"; }

            list.Add(new TurtleSystemReading
            {
                Key = "bollinger",
                Name = "布林格突破系统",
                Rule = "350 日均线 ± 2.5 倍标准差构成通道；前一日收盘穿越通道顶部/底部，则今日开盘做多/做空。",
                Signal = signal, Tone = tone,
                Detail = $"350 日均线 {sma350:N2}；标准差 {sd:N2}；上轨 {upper:N2}；下轨 {lower:N2}；收盘 {close:N2}。"
            });
        }

        // 3/4. 唐奇安趋势 / 定时退出唐奇安趋势：20 日突破入市，350/25 指数均线趋势过滤；普通版 10 日退出 + 2ATR 止损，定时版 80 日后退出且无止损。
        var ema350 = s.Ema(350);
        var ema25 = s.Ema(25);
        if (double.IsNaN(ema350[last]) || double.IsNaN(ema25[last]))
        {
            var detail = "数据不足：需要至少 351 根日 K 计算 350 日指数均线。";
            list.Add(new TurtleSystemReading { Key = "donchian-trend", Name = "唐奇安趋势系统", Rule = "20 日突破入市、10 日突破退出、2ATR 止损；25 日 EMA 在 350 日 EMA 之上只做多、之下只做空。", Signal = "数据不足", Detail = detail, Tone = "info" });
            list.Add(new TurtleSystemReading { Key = "donchian-time", Name = "定时退出唐奇安趋势系统", Rule = "与唐奇安趋势相同入市与过滤，但入市 80 个交易日后无条件退出，无止损。", Signal = "数据不足", Detail = detail, Tone = "info" });
        }
        else
        {
            var trendUp = ema25[last] > ema350[last];
            var upper20 = s.HighestHigh(last - 19, last);
            var lower20 = s.LowestLow(last - 19, last);
            var exit10 = s.LowestLow(last - 9, last);
            string signal;
            var tone = "info";
            if (trendUp && close >= upper20) { signal = "趋势过滤向上 + 站上 20 日高点 → 做多信号"; tone = "good"; }
            else if (!trendUp && close <= lower20) { signal = "趋势过滤向下 + 跌破 20 日低点 → 做空信号（A 股仅作风险提示）"; tone = "warn"; }
            else if (trendUp) signal = "趋势过滤只允许做多（等待 20 日高点突破）";
            else signal = "趋势过滤只允许做空（A 股不参与）";

            var detail = $"25 EMA {ema25[last]:N2} {(trendUp ? ">" : "<")} 350 EMA {ema350[last]:N2}；20 日高 {upper20:N2} / 低 {lower20:N2}；收盘 {close:N2}；10 日低点退出线 {exit10:N2}；2ATR 止损参考 {close - 2 * atr:N2}。";
            list.Add(new TurtleSystemReading
            {
                Key = "donchian-trend", Name = "唐奇安趋势系统",
                Rule = "20 日突破入市、10 日突破退出、2ATR 止损；25 日 EMA 在 350 日 EMA 之上只做多，之下只做空。",
                Signal = signal, Tone = tone, Detail = detail
            });
            list.Add(new TurtleSystemReading
            {
                Key = "donchian-time", Name = "定时退出唐奇安趋势系统",
                Rule = "与唐奇安趋势系统相同的入市与趋势过滤，但入市 80 个交易日后无条件退出，不设止损。",
                Signal = signal, Tone = tone,
                Detail = detail.Replace($"2ATR 止损参考 {close - 2 * atr:N2}。", "无止损，持有满 80 个交易日后退出。", StringComparison.Ordinal)
            });
        }

        // 5. 双重移动均线：100 日均线与 350 日均线交叉时反手，始终在市。
        var sma100 = s.Sma(last, 100);
        var prev100 = s.Sma(last - 1, 100);
        var prev350 = s.Sma(last - 1, 350);
        if (double.IsNaN(sma350) || double.IsNaN(sma100))
        {
            list.Add(new TurtleSystemReading { Key = "dual-ma", Name = "双重移动均线系统", Rule = "100 日均线上穿 350 日均线做多、下穿做空；始终在市，唯一退出点就是反向交叉。", Signal = "数据不足", Detail = needLong, Tone = "info" });
        }
        else
        {
            string signal, tone;
            if (!double.IsNaN(prev100) && !double.IsNaN(prev350) && prev100 <= prev350 && sma100 > sma350) { signal = "100 日均线上穿 350 日均线 → 做多信号"; tone = "good"; }
            else if (!double.IsNaN(prev100) && !double.IsNaN(prev350) && prev100 >= prev350 && sma100 < sma350) { signal = "100 日均线下穿 350 日均线 → 做空信号（A 股仅作风险提示）"; tone = "warn"; }
            else if (sma100 > sma350) { signal = "多头持仓（100 日均线在 350 日均线上方）"; tone = "good"; }
            else { signal = "空头持仓（100 日均线在 350 日均线下方，A 股不参与）"; tone = "warn"; }

            list.Add(new TurtleSystemReading
            {
                Key = "dual-ma", Name = "双重移动均线系统",
                Rule = "100 日均线上穿 350 日均线做多、下穿做空；始终在市，唯一的退出点就是反向交叉。",
                Signal = signal, Tone = tone,
                Detail = $"100 日均线 {sma100:N2}；350 日均线 {sma350:N2}；差值 {(sma100 - sma350):+0.00;-0.00;0.00}。"
            });
        }

        // 6. 三重移动均线：150 / 250 / 350 日均线；150 与 250 交叉交易，350 作趋势过滤。
        var sma150 = s.Sma(last, 150);
        var sma250 = s.Sma(last, 250);
        var prev150 = s.Sma(last - 1, 150);
        var prev250 = s.Sma(last - 1, 250);
        if (double.IsNaN(sma350) || double.IsNaN(sma250) || double.IsNaN(sma150))
        {
            list.Add(new TurtleSystemReading { Key = "triple-ma", Name = "三重移动均线系统", Rule = "150 日均线上穿 250 日均线时买卖，350 日均线充当趋势过滤器：只有 150 与 250 都在 350 同一侧才交易。", Signal = "数据不足", Detail = needLong, Tone = "info" });
        }
        else
        {
            string signal, tone;
            if (!double.IsNaN(prev150) && !double.IsNaN(prev250) && prev150 <= prev250 && sma150 > sma250)
            {
                if (sma150 > sma350 && sma250 > sma350) { signal = "150 上穿 250 且两者高于 350 → 做多信号"; tone = "good"; }
                else { signal = "150 上穿 250，但未同时站上 350 → 趋势过滤，不交易"; tone = "info"; }
            }
            else if (!double.IsNaN(prev150) && !double.IsNaN(prev250) && prev150 >= prev250 && sma150 < sma250)
            {
                if (sma150 < sma350 && sma250 < sma350) { signal = "150 下穿 250 且两者低于 350 → 做空信号（A 股仅作风险提示）"; tone = "warn"; }
                else { signal = "150 下穿 250，但未同时跌破 350 → 趋势过滤，不交易"; tone = "info"; }
            }
            else if (sma150 > sma250 && sma150 > sma350 && sma250 > sma350) { signal = "多头持仓（150 > 250，且均在 350 上方）"; tone = "good"; }
            else if (sma150 < sma250 && sma150 < sma350 && sma250 < sma350) { signal = "空头持仓（150 < 250，且均在 350 下方，A 股不参与）"; tone = "warn"; }
            else { signal = "均线排列不符合交易条件 → 过滤观望"; tone = "info"; }

            list.Add(new TurtleSystemReading
            {
                Key = "triple-ma", Name = "三重移动均线系统",
                Rule = "150 日均线上穿 250 日均线时做多、下穿时做空，前提是 150 与 250 都位于 350 日均线同一侧；350 日均线是趋势过滤器。",
                Signal = signal, Tone = tone,
                Detail = $"150 日均线 {sma150:N2}；250 日均线 {sma250:N2}；350 日均线 {sma350:N2}。"
            });
        }

        return list;
    }

    // ================================================================== 市场状态

    private static (string Name, string Detail) ClassifyMarket(Series s)
    {
        var last = s.Count - 1;
        var lookback = Math.Min(60, s.Count - 1);
        var start = last - lookback;
        var trend = s.Close[start] > 0 ? (s.Close[last] / s.Close[start] - 1) * 100 : 0;

        // 日收益率年化波动率
        var returns = new List<double>(lookback);
        for (var i = start + 1; i <= last; i++)
        {
            if (s.Close[i - 1] > 0)
                returns.Add(s.Close[i] / s.Close[i - 1] - 1);
        }

        double annVol = 0;
        if (returns.Count > 1)
        {
            var mean = returns.Average();
            var variance = returns.Sum(r => (r - mean) * (r - mean)) / (returns.Count - 1);
            annVol = Math.Sqrt(variance) * Math.Sqrt(252) * 100;
        }

        var nPct = s.Close[last] > 0 ? s.Atr[last] / s.Close[last] * 100 : 0;
        var trending = Math.Abs(trend) >= 8.0;
        var highVol = annVol >= 35.0 || nPct >= 2.5;
        var name = (trending, highVol) switch
        {
            (true, false) => "平静的趋势",
            (true, true) => "波动的趋势",
            (false, false) => "稳定平静",
            _ => "稳定波动"
        };
        var detail = $"近 {lookback} 个交易日涨跌 {trend:+0.0;-0.0;0.0}%，年化波动率 {annVol:0.0}%，N/股价 {nPct:0.00}%" +
                     (trending ? "（有趋势）" : "（无明确趋势）") + (highVol ? "，高波动" : "，低波动");
        return (name, detail);
    }

    // ================================================================== 结论与规则

    private static void BuildVerdict(TurtleAnalysis a)
    {
        var s1 = a.System1;
        var s2 = a.System2;
        var parts = new List<string>();
        if (s1.InPosition) parts.Add($"系统1 持仓 {s1.Units} 单位（均价 {s1.AvgEntry:N2}，止损 {s1.CurrentStop:N2}）");
        else if (s1.UsingBackupEntry) parts.Add($"系统1 空仓，等 55 日保障性突破 {s1.EntryUpper:N2}");
        else parts.Add($"系统1 空仓，向上突破 {s1.EntryUpper:N2} 入市");
        if (s2.InPosition) parts.Add($"系统2 持仓 {s2.Units} 单位（均价 {s2.AvgEntry:N2}，止损 {s2.CurrentStop:N2}）");
        else parts.Add($"系统2 空仓，向上突破 {s2.EntryUpper:N2} 入市");

        if (s1.InPosition || s2.InPosition)
        {
            a.Verdict = "系统持仓中 · 按规则管理";
            a.VerdictTone = "good";
        }
        else
        {
            var nearest = Math.Min(s1.EntryUpper, s2.EntryUpper);
            var gap = a.LastClose > 0 ? (nearest / a.LastClose - 1) * 100 : 0;
            if (gap <= 1.5)
            {
                a.Verdict = "接近突破 · 等待触发";
                a.VerdictTone = "info";
            }
            else if (a.MarketState is "波动的趋势" or "稳定波动")
            {
                a.Verdict = "高波动 / 震荡 · 空仓等待";
                a.VerdictTone = "warn";
            }
            else
            {
                a.Verdict = "空仓等待突破";
                a.VerdictTone = "info";
            }
        }

        a.Summary = $"{a.Name}（{a.Code}）收 {a.LastClose:N2}（{a.LastChangePct:+0.00;-0.00;0.00}%），N(ATR20) = {a.N:N2}（占股价 {a.NPercent:0.00}%），" +
                    $"1 个单位 {a.SharesPerUnitText}；{string.Join("；", parts)}。市场状态：{a.MarketState}（{a.MarketStateDetail}）。" +
                    (a.Source == "demo" ? " 当前为内置演示行情，接入 Python 后显示实时数据。" : string.Empty);
    }

    private static List<TurtleRuleNote> BuildRules() =>
    [
        new TurtleRuleNote
        {
            Group = "完整交易系统",
            Title = "交易系统必须回答的六个问题",
            Text = "市场：买卖什么？头寸规模：买卖多少？入市：什么时候买卖？止损：什么时候放弃一个亏损的头寸？退出：什么时候退出一个赢利的头寸？战术：怎么买卖？海龟法则没有给交易者留下主观思考的余地。"
        },
        new TurtleRuleNote
        {
            Group = "头寸规模",
            Title = "N 与头寸单位",
            Text = "N = 真实波动幅度的 20 日指数移动平均值（ATR）。真实波动幅度 TR = Max(H−L, H−PDC, PDC−L)；首次 N 取 20 日 TR 简单平均，之后 N =（19 × 前日 N + 当日 TR）÷ 20。1 个 N 的价格变动 = 账户净值的 1%；1 个单位的股数 = 账户 1% ÷ N。波动越大的股票，持有单位越少，让不同市场的头寸风险相等。"
        },
        new TurtleRuleNote
        {
            Group = "入市",
            Title = "系统1（短期）与系统2（长期）",
            Text = "系统1：价格超越过去 20 日最高点 1 个最小单位，立即买入 1 个单位；跌破 20 日最低点做空。但如果上一次突破是盈利性突破，当前 20 日突破信号将被忽略，改在 55 日突破点（保障性突破）入市，以免错过重大趋势。系统2：价格超越过去 55 日最高点即买入，所有 55 日突破都有效；跌破 55 日低点做空。"
        },
        new TurtleRuleNote
        {
            Group = "加仓",
            Title = "逐步建仓",
            Text = "在突破点建立 1 个单位，然后按 1/2N 的价格间隔逐步加仓，最多 4 个单位；间隔以上一份定单的实际成交价为基础。市场足够活跃时，可能一天内加满 4 个单位。"
        },
        new TurtleRuleNote
        {
            Group = "止损",
            Title = "2N 止损与双重损失备选",
            Text = "任何一笔交易的风险都不得超过 2%：多头止损设在入市价下方 2N（空头上方 2N）。加仓后，之前单位的止损相应调整，使整个头寸的止损与最新添加单位相距 2N。备选“双重损失”策略：每笔风险上限 0.5%（1/2N 止损），止损离场后价格回到最初入市价时重新建仓；好处是无需随加仓调整前单位止损，4 个单位合计风险不超过 2%。"
        },
        new TurtleRuleNote
        {
            Group = "退出",
            Title = "10 日 / 20 日反向突破",
            Text = "系统1：多头在价格跌破过去 10 日最低点时退出；系统2：多头在跌破过去 20 日最低点时退出；空头反之。退出时所有单位一起离场。海龟们不挂止损单，而是观察市场并在价格达到止损/退出价位时果断下单；限价单通常优于市价单；急变市场中保持冷静，等市场稳定再行动。"
        },
        new TurtleRuleNote
        {
            Group = "头寸限制",
            Title = "四个层面的限制",
            Text = "① 单个市场：同一方向最多 4 个头寸单位；② 高度关联的多个市场：同一方向最多 6 个单位；③ 松散关联的多个市场：同一方向最多 10 个单位；④ 单个方向（多头或空头）总计最多 12 个单位。1987 年股崩次日，正是头寸限制帮海龟挽回了巨额损失。"
        },
        new TurtleRuleNote
        {
            Group = "战术与资金管理",
            Title = "买强卖弱、账户调整与生存第一",
            Text = "多个信号同时出现时，在同一类市场中做多最强的、做空最弱的；同一时间只选一个月份的合约、只建立一个单位。账户规模每年调整：亏损初始账户的 10%，名义账户规模就缩减 20%，直到净值恢复年初水平。每笔交易风险相同、生存第一；每年 20%～30% 的稳定回报在复利下已足够惊人，追求 100%～200% 会大幅提高破产概率。"
        },
        new TurtleRuleNote
        {
            Group = "第十章",
            Title = "六个海龟式交易系统",
            Text = "ATR 通道突破（350 日均线 ± 7ATR / − 3ATR）；布林格突破（350 日均线 ± 2.5 倍标准差）；唐奇安趋势（20 日突破 / 10 日退出、350/25 EMA 趋势过滤、2ATR 止损）；定时退出唐奇安趋势（80 天后退出、无止损）；双重移动均线（100 与 350 日均线交叉，始终在市）；三重移动均线（150 / 250 / 350 日均线，350 作过滤）。第六章测试中，双重均线与定时退出系统表现突出；给双均线、三重均线加止损反而让全部指标变差——走势跟踪的衰落多来自利润返还，而不是入市风险。"
        },
        new TurtleRuleNote
        {
            Group = "衡量系统",
            Title = "优势、期望值与风险指标",
            Text = "优势比率（E 比率）= 入市后平均最大有利变动 MFE ÷ 平均最大不利变动 MAE，均以入市时的 ATR 标准化；唐奇安 20 日突破 E70 比率约 1.20，加趋势过滤后 E120 升至约 1.6。R 乘数把每笔盈亏表示为初始风险（1R = 1 单位 2N 止损 = 账户 2%）的倍数。衡量风险：最大衰落、最长衰落期、回报标准差；衡量回报：平均复合增长率（CAGR）；综合指标：MAR 比率 = CAGR ÷ 最大衰落。"
        },
        new TurtleRuleNote
        {
            Group = "认知偏差（第二章）",
            Title = "情绪陷阱与八种偏差",
            Text = "损失厌恶、沉没成本效应、处置效应、结果偏好、近期偏好、锚定效应、潮流效应（羊群效应）、小数定律。应对方式：从概率角度思考问题，承认单笔交易结果无关对错，坚持机械法则，对自己的交易结果负责。"
        },
        new TurtleRuleNote
        {
            Group = "市场状态（第二章）",
            Title = "四种状态",
            Text = "稳定平静（小范围波动）、稳定波动（日间/周间大波动但无月际变化）、平静的趋势（数月缓慢运动且少有剧烈回调）、波动的趋势（大变化伴随偶尔剧烈短期逆转）。趋势跟踪者最喜欢平静的趋势；反趋势交易者喜欢稳定中有波动的市场。"
        },
        new TurtleRuleNote
        {
            Group = "成功海龟的四个原则（第十四章）",
            Title = "掌握优势 · 管理风险 · 坚定不移 · 简单明了",
            Text = "1. 掌握优势：找到期望值为正的交易策略；2. 管理风险：控制风险、守住阵地，否则正期望系统也等不到兑现那天；3. 坚定不移：唯有坚定不移地执行，才能获得系统的正期望值；4. 简单明了：长久来看，简单的系统比复杂的系统更有生命力。"
        }
    ];
}
