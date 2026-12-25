using StockNext.Data.Models;

namespace StockNext.Data.Services;

/// <summary>
/// 内置演示数据。Python / tkshare 不可用时，界面仍能完整走通：
/// 行情、选股、板块上下游、策略、报告全部有真实形状的数据，只把来源标成 demo。
/// 数据按固定种子生成，每次启动一致，便于对照与截图。
/// </summary>
public static class DemoData
{
    private static readonly (string Code, string Name, string Sector)[] Seeds =
    [
        ("688981", "中芯国际", "半导体"),
        ("603501", "韦尔股份", "半导体"),
        ("002371", "北方华创", "半导体"),
        ("688012", "中微公司", "半导体"),
        ("300661", "圣邦股份", "半导体"),
        ("688008", "澜起科技", "半导体"),
        ("300308", "中际旭创", "通信设备"),
        ("300502", "新易盛", "通信设备"),
        ("002230", "科大讯飞", "人工智能"),
        ("000977", "浪潮信息", "人工智能"),
        ("603019", "中科曙光", "人工智能"),
        ("688041", "海光信息", "人工智能"),
        ("002415", "海康威视", "消费电子"),
        ("002475", "立讯精密", "消费电子"),
        ("601138", "工业富联", "消费电子"),
        ("000725", "京东方A", "消费电子"),
        ("002241", "歌尔股份", "消费电子"),
        ("300433", "蓝思科技", "消费电子"),
        ("300750", "宁德时代", "锂电池"),
        ("002594", "比亚迪", "汽车整车"),
        ("601012", "隆基绿能", "光伏"),
        ("300274", "阳光电源", "光伏"),
        ("002460", "赣锋锂业", "锂电池"),
        ("688599", "天合光能", "光伏"),
        ("601633", "长城汽车", "汽车整车"),
        ("600104", "上汽集团", "汽车整车"),
        ("000625", "长安汽车", "汽车整车"),
        ("601238", "广汽集团", "汽车整车"),
        ("002050", "三花智控", "汽车零部件"),
        ("603596", "伯特利", "汽车零部件"),
        ("002920", "德赛西威", "汽车电子"),
        ("603786", "科博达", "汽车电子"),
        ("600519", "贵州茅台", "白酒"),
        ("000858", "五粮液", "白酒"),
        ("000568", "泸州老窖", "白酒"),
        ("600809", "山西汾酒", "白酒"),
        ("600887", "伊利股份", "食品饮料"),
        ("601888", "中国中免", "食品饮料"),
        ("600690", "海尔智家", "家电"),
        ("000333", "美的集团", "家电"),
        ("600276", "恒瑞医药", "创新药"),
        ("603259", "药明康德", "创新药"),
        ("300760", "迈瑞医疗", "医疗器械"),
        ("300015", "爱尔眼科", "医疗器械"),
        ("600196", "复星医药", "创新药"),
        ("000538", "云南白药", "创新药"),
        ("600036", "招商银行", "银行"),
        ("601166", "兴业银行", "银行"),
        ("000001", "平安银行", "银行"),
        ("601318", "中国平安", "保险"),
        ("601601", "中国太保", "保险"),
        ("600030", "中信证券", "证券"),
        ("601688", "华泰证券", "证券"),
        ("601899", "紫金矿业", "有色金属"),
        ("603993", "洛阳钼业", "有色金属"),
        ("601857", "中国石油", "石油石化"),
        ("600028", "中国石化", "石油石化"),
        ("601088", "中国神华", "煤炭"),
        ("600900", "长江电力", "电力"),
        ("600760", "中航沈飞", "国防军工"),
        ("000768", "中航西飞", "国防军工"),
        ("002179", "中航光电", "国防军工")
    ];

    private static readonly Lazy<List<StockQuote>> s_stocks = new(BuildStocks);
    private static readonly Lazy<List<SectorChain>> s_chains = new(BuildChains);

    public static IReadOnlyList<StockQuote> Stocks => s_stocks.Value;

    public static IReadOnlyList<SectorChain> Chains => s_chains.Value;

    public static MarketSnapshot Market()
    {
        var random = new Random(20261207);
        var trend = new List<MarketPoint>(90);
        var value = 3168.0;
        var today = DateTime.Today;
        for (var i = 89; i >= 0; i--)
        {
            // 缓慢上行的指数，带几段回撤，形状像真实的日线。
            var drift = 0.0011 + 0.0042 * Math.Sin((90 - i) / 11.0) + (random.NextDouble() - 0.5) * 0.012;
            value *= 1 + drift;
            trend.Add(new MarketPoint
            {
                Date = today.AddDays(-i),
                Close = Math.Round(value, 2),
                Volume = Math.Round(3200 + 900 * Math.Sin((90 - i) / 7.0) + random.NextDouble() * 700, 0)
            });
        }

        var last = trend[^1];
        var prev = trend[^2];
        var stocks = Stocks;
        var sectors = stocks
            .GroupBy(s => s.Sector)
            .Select(g =>
            {
                var leader = g.OrderByDescending(s => s.ChangePercent).First();
                return new SectorPerformance
                {
                    Name = g.Key,
                    ChangePercent = Math.Round(g.Average(s => s.ChangePercent), 2),
                    LeaderCode = leader.Code,
                    LeaderName = leader.Name,
                    NetInflow = Math.Round(g.Sum(s => s.TurnoverRate * s.MarketCap / 100) * 0.18, 1)
                };
            })
            .OrderByDescending(s => s.ChangePercent)
            .ToList();

        return new MarketSnapshot
        {
            AsOf = DateTime.Now,
            Source = "demo",
            IndexName = "上证指数",
            IndexCode = "000001.SH",
            IndexValue = last.Close,
            IndexChangePercent = Math.Round((last.Close / prev.Close - 1) * 100, 2),
            Turnover = 9860,
            UpCount = stocks.Count(s => s.ChangePercent > 0) * 42,
            DownCount = stocks.Count(s => s.ChangePercent < 0) * 31,
            FlatCount = 412,
            LimitUp = 58,
            LimitDown = 7,
            Trend = trend,
            HotSectors = sectors.Take(6).ToList(),
            TopGainers = stocks.OrderByDescending(s => s.ChangePercent).Take(6).ToList(),
            TopLosers = stocks.OrderBy(s => s.ChangePercent).Take(6).ToList(),
            Note = "内置演示数据：接入 Python 后自动切换为实时行情。"
        };
    }

    public static ScreenResult Screen(ScreenRequest request, string strategyName)
    {
        var all = Stocks.AsEnumerable();
        var universe = request.Universe;
        all = universe switch
        {
            "sh" => all.Where(s => s.Code.StartsWith("60") || s.Code.StartsWith("68")),
            "sz" => all.Where(s => s.Code.StartsWith("00") || s.Code.StartsWith("30")),
            "cyb" => all.Where(s => s.Code.StartsWith("30")),
            "kcb" => all.Where(s => s.Code.StartsWith("68")),
            _ => all
        };

        var conditions = new List<string>();
        foreach (var step in request.Steps)
        {
            var parameters = step.Params;
            string Get(string key) => parameters.TryGetValue(key, out var value) ? value : string.Empty;
            double Num(string key) => double.TryParse(Get(key), out var value) ? value : double.NaN;

            switch (step.Kind)
            {
                case "sector":
                {
                    var sector = Get("sector");
                    if (!string.IsNullOrWhiteSpace(sector))
                    {
                        all = all.Where(s => s.Sector.Contains(sector, StringComparison.Ordinal));
                        conditions.Add($"行业：{sector}");
                    }

                    break;
                }
                case "price":
                {
                    var min = Num("min");
                    var max = Num("max");
                    if (!double.IsNaN(min))
                        all = all.Where(s => s.Price >= min);
                    if (!double.IsNaN(max))
                        all = all.Where(s => s.Price <= max);
                    conditions.Add($"股价 {FormatRange(min, max)}");
                    break;
                }
                case "change":
                {
                    var min = Num("min");
                    var max = Num("max");
                    if (!double.IsNaN(min))
                        all = all.Where(s => s.ChangePercent >= min);
                    if (!double.IsNaN(max))
                        all = all.Where(s => s.ChangePercent <= max);
                    conditions.Add($"涨跌幅 {FormatRange(min, max, "%")}");
                    break;
                }
                case "pe":
                {
                    var max = Num("max");
                    var min = Num("min");
                    if (!double.IsNaN(min))
                        all = all.Where(s => s.Pe >= min);
                    if (!double.IsNaN(max))
                        all = all.Where(s => s.Pe > 0 && s.Pe <= max);
                    conditions.Add($"市盈率 (TTM) {FormatRange(min, max)}");
                    break;
                }
                case "cap":
                {
                    var min = Num("min");
                    var max = Num("max");
                    if (!double.IsNaN(min))
                        all = all.Where(s => s.MarketCap >= min);
                    if (!double.IsNaN(max))
                        all = all.Where(s => s.MarketCap <= max);
                    conditions.Add($"市值 {FormatRange(min, max, " 亿")}");
                    break;
                }
                case "turnover":
                {
                    var min = Num("min");
                    if (!double.IsNaN(min))
                        all = all.Where(s => s.TurnoverRate >= min);
                    conditions.Add($"换手率 ≥ {min:0.#}%");
                    break;
                }
                case "volume":
                {
                    var min = Num("min");
                    if (!double.IsNaN(min))
                        all = all.Where(s => s.VolumeRatio >= min);
                    conditions.Add($"量比 ≥ {min:0.#}");
                    break;
                }
                case "rsi":
                {
                    var min = Num("min");
                    var max = Num("max");
                    if (!double.IsNaN(min))
                        all = all.Where(s => s.Rsi14 >= min);
                    if (!double.IsNaN(max))
                        all = all.Where(s => s.Rsi14 <= max);
                    conditions.Add($"RSI(14) {FormatRange(min, max)}");
                    break;
                }
                case "ma":
                {
                    var mode = Get("mode");
                    if (mode is "above" or "")
                        all = all.Where(s => s.Price >= s.Ma20);
                    else
                        all = all.Where(s => s.Price < s.Ma20);
                    conditions.Add(mode == "below" ? "股价低于 20 日均线" : "股价站上 20 日均线");
                    break;
                }
                case "keyword":
                {
                    var keyword = Get("keyword");
                    if (!string.IsNullOrWhiteSpace(keyword))
                    {
                        all = all.Where(s => s.Name.Contains(keyword, StringComparison.Ordinal)
                                             || s.Code.Contains(keyword, StringComparison.Ordinal));
                        conditions.Add($"关键词：{keyword}");
                    }

                    break;
                }
            }
        }

        var ordered = all
            .OrderByDescending(s => s.ChangePercent + s.VolumeRatio * 0.6 + (s.Price >= s.Ma20 ? 0.8 : 0))
            .Take(Math.Clamp(request.Limit <= 0 ? 50 : request.Limit, 1, 200))
            .ToList();

        return new ScreenResult
        {
            GeneratedAt = DateTime.Now,
            Source = "demo",
            StrategyName = strategyName,
            Matched = ordered.Count,
            Scanned = Stocks.Count,
            Conditions = conditions.Count == 0 ? ["全市场扫描"] : conditions,
            Rows = ordered,
            Note = "内置演示数据：接入 Python 后自动切换为实时选股。"
        };
    }

    private static List<StockQuote> BuildStocks()
    {
        var list = new List<StockQuote>(Seeds.Length);
        foreach (var (code, name, sector) in Seeds)
            list.Add(BuildQuote(code, name, sector));
        return list;
    }

    private static StockQuote BuildQuote(string code, string name, string sector)
    {
        var seed = code.Aggregate(17, (acc, ch) => acc * 31 + ch);
        var local = new Random(seed);
        var price = Math.Round(4 + local.NextDouble() * local.NextDouble() * 240, 2);
        var change = Math.Round((local.NextDouble() - 0.46) * 9.6, 2);
        var ma20 = Math.Round(price * (0.9 + local.NextDouble() * 0.22), 2);
        var ma5 = Math.Round(price * (0.965 + local.NextDouble() * 0.06), 2);
        var rsi = Math.Round(24 + local.NextDouble() * 62, 1);
        var turnover = Math.Round(0.3 + local.NextDouble() * local.NextDouble() * 16, 2);
        var cap = Math.Round(60 + local.NextDouble() * local.NextDouble() * 22000, 1);
        var pe = Math.Round(6 + local.NextDouble() * local.NextDouble() * 120, 1);
        var ratio = Math.Round(0.4 + local.NextDouble() * 4.2, 2);

        var signals = new List<string>();
        if (price >= ma20 && change > 0)
            signals.Add("多头");
        if (rsi < 32)
            signals.Add("超卖");
        else if (rsi > 72)
            signals.Add("超买");
        if (ratio >= 1.8)
            signals.Add("放量");
        if (change >= 5)
            signals.Add("强势");
        if (signals.Count == 0)
            signals.Add("观察");

        return new StockQuote
        {
            Code = code,
            Name = name,
            Sector = sector,
            Price = price,
            ChangePercent = change,
            TurnoverRate = turnover,
            MarketCap = cap,
            Pe = pe,
            Rsi14 = rsi,
            VolumeRatio = ratio,
            Ma5 = ma5,
            Ma20 = ma20,
            Signals = signals
        };
    }

    private static readonly string[] ConstituentPrefixes =
    [
        "华芯", "中微", "晶盛", "拓瑞", "盛达", "北科", "南光", "精锐",
        "海纳", "天芯", "联合", "微电", "科瑞", "东晶", "恒芯", "博杰",
        "晟睿", "启明", "光驰", "华创", "泰和", "瑞芯", "凯达", "新源"
    ];

    private static readonly string[] ConstituentSuffixes =
    [
        "科技", "电子", "半导体", "装备", "精密", "材料", "智能", "微电", "传感", "股份", "光电", "自动化"
    ];

    /// <summary>演示模式的产业链成分股：环节规模取桑基图里的权重，保证图上标 42 家时列表里真有 42 家。</summary>
    private static List<StockQuote> BuildChainStocks(IReadOnlyList<SectorTier> tiers, IReadOnlyList<SectorLink> links)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var tier in tiers)
            foreach (var sector in tier.Sectors)
                counts.TryAdd(sector, 0);

        foreach (var link in links)
        {
            var value = Math.Max(1, (int)Math.Round(link.Value));
            counts[link.Source] = Math.Max(counts.GetValueOrDefault(link.Source), value);
            counts[link.Target] = Math.Max(counts.GetValueOrDefault(link.Target), value);
        }

        var list = new List<StockQuote>();
        var sequence = 0;
        foreach (var tier in tiers)
        {
            foreach (var sector in tier.Sectors)
            {
                var target = counts.GetValueOrDefault(sector);
                var known = Seeds.Where(seed => string.Equals(seed.Sector, sector, StringComparison.Ordinal)).ToList();
                var sectorSeed = sector.Aggregate(31, (acc, ch) => unchecked(acc * 131 + ch));
                for (var i = 0; i < target; i++)
                {
                    if (i < known.Count)
                    {
                        list.Add(BuildQuote(known[i].Code, known[i].Name, sector));
                        continue;
                    }

                    var slot = sectorSeed + i - known.Count;
                    var prefix = ConstituentPrefixes[(slot & 0x7FFFFFFF) % ConstituentPrefixes.Length];
                    var suffix = ConstituentSuffixes[((slot & 0x7FFFFFFF) / ConstituentPrefixes.Length + (sectorSeed & 0xFF)) % ConstituentSuffixes.Length];
                    var code = (301000 + ++sequence).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    list.Add(BuildQuote(code, prefix + suffix, sector));
                }
            }
        }

        return list;
    }

    private static List<SectorChain> BuildChains()
    {
        SectorChain Chain(
            string id, string name, string summary, string[] up, string[] mid, string[] down,
            (string From, string To, double Value)[] links)
        {
            var tiers = new List<SectorTier>
            {
                new() { Title = "上游", Description = "原材料、设备与核心零部件", Sectors = [.. up] },
                new() { Title = "中游", Description = "制造、集成与关键技术", Sectors = [.. mid] },
                new() { Title = "下游", Description = "终端需求与应用场景", Sectors = [.. down] }
            };
            var chainLinks = links
                .Select(l => new SectorLink { Source = l.From, Target = l.To, Value = l.Value })
                .ToList();
            return new SectorChain
            {
                Id = id,
                Name = name,
                Summary = summary,
                Tiers = tiers,
                Links = chainLinks,
                // 每个环节的成分股数量与桑基图里标注的数值对应，点击任一环节能看到完整名单。
                Stocks = BuildChainStocks(tiers, chainLinks)
                    .OrderByDescending(s => s.ChangePercent)
                    .ToList()
            };
        }

        return
        [
            Chain(
                "semiconductor", "半导体产业链",
                "设备与材料决定产能，设计与制造决定毛利，下游的消费电子、汽车电子与 AI 算力决定景气度。",
                ["半导体设备", "半导体材料", "EDA"],
                ["芯片设计", "晶圆制造", "封装测试"],
                ["消费电子", "汽车电子", "人工智能"],
                [
                    ("半导体设备", "晶圆制造", 42), ("半导体材料", "晶圆制造", 26), ("EDA", "芯片设计", 18),
                    ("晶圆制造", "封装测试", 34), ("芯片设计", "封装测试", 22),
                    ("封装测试", "消费电子", 30), ("封装测试", "汽车电子", 16), ("封装测试", "人工智能", 18)
                ]),
            Chain(
                "ev", "新能源汽车链",
                "锂资源与材料价格决定成本，电池与电驱决定性能，整车价格战与储能需求决定利润分配。",
                ["锂矿", "正极材料", "负极材料", "电解液"],
                ["动力电池", "电机电控", "汽车零部件"],
                ["汽车整车", "充电桩", "储能"],
                [
                    ("锂矿", "正极材料", 30), ("正极材料", "动力电池", 34), ("负极材料", "动力电池", 18),
                    ("电解液", "动力电池", 14), ("动力电池", "汽车整车", 40), ("电机电控", "汽车整车", 20),
                    ("汽车零部件", "汽车整车", 16), ("动力电池", "储能", 18), ("汽车整车", "充电桩", 12)
                ]),
            Chain(
                "ai", "人工智能算力链",
                "芯片与光模块是算力基础设施，服务器与交换机承接资本开支，云与大模型应用兑现需求。",
                ["AI 芯片", "光模块", "PCB"],
                ["服务器", "交换机", "液冷"],
                ["云计算", "大模型", "人工智能"],
                [
                    ("AI 芯片", "服务器", 38), ("光模块", "交换机", 26), ("PCB", "服务器", 14),
                    ("服务器", "云计算", 30), ("交换机", "云计算", 22), ("液冷", "服务器", 10),
                    ("云计算", "大模型", 28), ("大模型", "人工智能", 24)
                ]),
            Chain(
                "solar", "光伏产业链",
                "硅料与硅片价格周期决定中游盈利，组件与逆变器出海打开空间，电站运营看装机与电价。",
                ["硅料", "硅片", "光伏玻璃"],
                ["电池片", "组件", "逆变器"],
                ["电站运营", "储能", "光伏"],
                [
                    ("硅料", "硅片", 30), ("硅片", "电池片", 26), ("光伏玻璃", "组件", 12),
                    ("电池片", "组件", 28), ("组件", "电站运营", 34), ("逆变器", "电站运营", 18),
                    ("逆变器", "储能", 14), ("组件", "光伏", 20)
                ]),
            Chain(
                "pharma", "医药创新链",
                "原料药与 CRO 提供研发与制造成本，创新药与器械决定产品力，医院与零售决定放量。",
                ["原料药", "CRO", "生命科学上游"],
                ["创新药", "医疗器械", "疫苗"],
                ["医院", "零售药店", "创新药"],
                [
                    ("原料药", "创新药", 22), ("CRO", "创新药", 30), ("生命科学上游", "医疗器械", 16),
                    ("创新药", "医院", 26), ("医疗器械", "医院", 20), ("创新药", "零售药店", 14),
                    ("疫苗", "医院", 10)
                ]),
            Chain(
                "consumer", "白酒消费链",
                "粮食与包装是成本端，酿造与品牌是核心壁垒，渠道与终端决定动销与价格体系。",
                ["粮食", "包装材料"],
                ["白酒酿造", "食品饮料"],
                ["商超渠道", "电商", "餐饮"],
                [
                    ("粮食", "白酒酿造", 24), ("包装材料", "白酒酿造", 10),
                    ("白酒酿造", "商超渠道", 26), ("白酒酿造", "电商", 12),
                    ("食品饮料", "商超渠道", 18), ("食品饮料", "餐饮", 14)
                ])
        ];
    }

    public static List<string> SectorCatalog()
        => Stocks.Select(s => s.Sector).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();

    public static string NameOf(string code)
        => Stocks.FirstOrDefault(s => s.Code == code)?.Name ?? code;

    /// <summary>
    /// 海龟分析用的内置演示日线：固定种子生成 760 根带趋势/震荡切换的 OHLC，
    /// Python 未就绪或行情接口限流时仍可完整验证 N、通道、加仓与回测。
    /// </summary>
    public static TurtlePriceSeries TurtleSeries(string code, string? name = null)
    {
        var known = Stocks.FirstOrDefault(s => s.Code == code);
        var seed = code.Aggregate(20261224, (acc, ch) => unchecked(acc * 31 + ch));
        var random = new Random(seed);
        var count = 760;
        const double tick = 0.01;

        var tradingDays = new List<DateTime>(count);
        var cursor = DateTime.Today;
        while (tradingDays.Count < count)
        {
            if (cursor.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                tradingDays.Add(cursor);
            cursor = cursor.AddDays(-1);
        }

        tradingDays.Reverse();

        var price = known is not null ? Math.Max(6, known.Price) : Math.Round(8 + random.NextDouble() * random.NextDouble() * 180, 2);
        var drift = 0.0008;
        var sigma = 0.018;
        var regimeLeft = 0;
        var bars = new List<PriceBar>(count);

        for (var i = 0; i < count; i++)
        {
            if (regimeLeft-- <= 0)
            {
                regimeLeft = 55 + random.Next(55);
                drift = random.NextDouble() switch
                {
                    < 0.38 => 0.0018 + random.NextDouble() * 0.0016,   // 上涨趋势
                    < 0.68 => -0.0014 - random.NextDouble() * 0.0012,  // 下跌趋势
                    _ => (random.NextDouble() - 0.5) * 0.0006          // 横盘震荡
                };
                sigma = 0.011 + random.NextDouble() * 0.022;
            }

            var gap = (random.NextDouble() - 0.5) * sigma * 0.9;
            var open = Math.Max(tick, price * (1 + gap));
            // 近似正态的日收益（两次均匀分布相加）
            var shock = (random.NextDouble() + random.NextDouble() - 1.0) * sigma * 1.7;
            var close = Math.Max(tick, open * (1 + drift + shock));
            var spread = Math.Abs(close - open) + price * sigma * (0.25 + random.NextDouble() * 0.7);
            var high = Math.Max(open, close) + spread * random.NextDouble() * 0.6;
            var low = Math.Max(tick, Math.Min(open, close) - spread * random.NextDouble() * 0.6);
            var volume = Math.Round((0.6 + random.NextDouble() * 1.8) * (known is not null ? 4_000_000 : 12_000_000), 0);

            bars.Add(new PriceBar
            {
                Date = tradingDays[i].ToString("yyyy-MM-dd"),
                Open = Math.Round(open, 2),
                High = Math.Round(high, 2),
                Low = Math.Round(low, 2),
                Close = Math.Round(close, 2),
                Volume = volume
            });
            price = close;
        }

        return new TurtlePriceSeries
        {
            Code = code,
            Name = !string.IsNullOrWhiteSpace(name) ? name! : NameOf(code),
            Source = "demo",
            Adjust = "qfq",
            Note = "内置演示日线（固定种子生成，仅用于验证规则与流程）",
            Bars = bars
        };
    }

    private static string FormatRange(double min, double max, string unit = "")
    {
        var hasMin = !double.IsNaN(min);
        var hasMax = !double.IsNaN(max);
        if (hasMin && hasMax)
            return $"{min:0.##}–{max:0.##}{unit}";
        if (hasMin)
            return $"≥ {min:0.##}{unit}";
        if (hasMax)
            return $"≤ {max:0.##}{unit}";
        return "不限";
    }
}
