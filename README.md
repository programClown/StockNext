# StockNext

面向 A 股个人研究的策略选股工作台：实时行情（Tushare Pro 优先，akshare / tkshare 兜底）、条件选股、可拖拽的策略脑图、AI 自然语言选股、板块上下游图谱、按《手把手教你读财报》逐项提取与排雷的财报研读、按《海龟交易法则》分析个股的海龟法则、Markdown 研报，以及一个随程序打包、免安装的 Python 环境。

Windows · .NET 10 · Avalonia 12.2.1 · TKCode.Arc 1.3.2 · SQLite · Tushare Pro · 内置 CPython（tushare / tkshare / akshare）· Native AOT

---

## 它有什么

| 能力 | 说明 |
| --- | --- |
| 市场总览 | 上证指数 90 日走势、成交额、涨跌家数、涨停/跌停、强势板块净流入、涨跌幅榜；**红涨绿跌**（指数曲线、涨跌幅徽章、DataGrid 涨跌幅列全部按 A 股习惯着色）；支持一键刷新与生成复盘报告 |
| 条件选股 | 股票池、行业、涨跌幅、PE、市值、换手率、量比、RSI、20 日均线、关键词组合过滤；结果用 Arc DataGrid 展示，可排序、筛选、导出 CSV/Excel |
| 策略脑图 | 基于 `WorkflowCanvas` 的可拖拽工作流：节点、连线、撤销/重做、框选、自动布局、缩放与小地图；每个节点可改参数，保存到 SQLite，运行后回放节点状态并生成报告 |
| 板块图谱 | 6 条产业链（半导体、新能源车、AI 算力、光伏、医药、白酒消费），用 `SankeyFlow` 展示上游 → 中游 → 下游的流向，附环节说明与成分股表现 |
| 财报研读 | 选择本地 PDF 或输入代码从巨潮资讯网下载年报/半年报/季报；按《手把手教你读财报》的框架提取审计意见、重要提示、合并三表、主要会计数据与财务指标、董事会报告要点（分红、研发、客户集中度、员工与人均薪酬），并逐条给出排除项 / 警示项 / 正面观察 / 优质企业 5 条 / 现金流量表肖像 / 舞弊信号；结果整份 JSON 写入 SQLite，同时生成 Markdown 研报 |
| 海龟法则 | 输入 A 股代码与账户资金，按《海龟交易法则》计算 N（ATR20）、系统1（20日突破/10日退出）与系统2（55日突破/20日退出）的当前状态与持仓、四单位分批建仓与 2N 止损计划、第十章六个海龟式系统读数，以及只做多历史回测（胜率、R 乘数、期望值、CAGR、最大衰落、MAR）；附原版法则与成功海龟四原则 |
| 报告中心 | 市场复盘 / 选股报告 / 产业链 / 财报研读 / 海龟分析自动写入 SQLite 并导出 Markdown；`arc:Markdown` 直接渲染标题、表格、引用与风险提示；支持单条删除、顶部「全部删除」（弹出确认对话框，同时清理数据库记录与 `reports` 目录里的 Markdown） |
| AI 投研 | 用一句中文描述想法，AI（或本地规则）把它拆成行业、涨跌幅、PE、市值、RSI、均线等节点；生成结果与历史保存到 SQLite，一键载入脑图继续修改、运行 |
| Python 脚本 | 发布版自带 CPython 与 tushare / akshare / pandas，目标机无需安装 Python；配置 Tushare Token 后行情、选股、海龟日线全部优先走 Tushare Pro（2000 积分接口 daily_basic / moneyflow 可用），并把可复用行情缓存到 `数据目录\cache`；对照 `requirements.txt` 可视化显示已安装 / 可更新 / 缺失的库，可一键安装或更新；列出内置与自定义脚本，运行日志实时滚动 |
| 明暗主题 | 深色 / 浅色 / 跟随系统；8 套 Arc 强调色；标题栏 `ThemeSwitcher` 一点全局换肤，选择写回 `config.json` |
| 本地化数据 | 启动时自动创建仓库根 / exe 旁的 `data\` 目录：SQLite、配置、`tushare.json`、报告、财报原件、脚本、行情缓存、日志全部在里面；设置页可查看占用并一键清理缓存 |
| 演示数据 | Python 未就绪、上游限流或断网时优先展示上次缓存的行情，再回退到内置演示数据，所有页面仍可完整操作，来源会明确标注 |

界面全部由 TKCode.Arc 组件搭成：`ArcWindow` / `TitleBar` / `Sidebar` 做外壳，`MetricCard`、`LineChart`、`DonutChart`、`SankeyFlow`、`DataGrid`、`WorkflowCanvas`、`Markdown`、`Input`、`Select`、`Switch`、`Badge`、`SegmentedControl`、`SettingsPage` 做内容。所有列表都使用虚拟化容器（`ListBox` + `VirtualizingStackPanel` 或 `arc:DataGrid`），不再使用非虚拟化的 `ItemsRepeater`。颜色、圆角、字号只走 ArcDesign 令牌，不硬编码色值。

## 快速开始

需要 Windows 10/11 与 .NET 10 SDK。

```powershell
dotnet build StockNext.slnx -c Debug
dotnet run --project src/StockNext
```

首次启动会：

1. 在数据目录创建 `data\` 文件夹（开发模式为仓库根 `data\`，发布版为 exe 同目录 `data\`）与 SQLite 数据库；
2. 在 `data\` 下建立 `reports\`、`filings\`、`scripts\`、`cache\`、`logs\` 等子目录，并写一份 `README.txt` 说明每个文件 / 文件夹的用途；
3. 把内置 Python 脚本复制到 `data\scripts\`；
4. 优先使用发布目录里的 `python`（内置 CPython），没有时再探测本机 Python；都没有时以演示数据运行，界面完全可用。

### 接入 Tushare Pro（推荐）

在「设置 → 数据源 → Tushare Token」粘贴 token 并点「测试 Tushare 连接与积分」，再点「保存设置」。token 会同时写入：

- `data\tushare.json`（独立记录，方便备份 / 查看；`config.json` 被重置时也能自动恢复）；
- `data\config.json`（应用设置）。

配置后：

- 行情快照优先用 `tushare daily + daily_basic + stock_basic` 拼全市场，指数走势用 `index_daily`，主力净流入用 `moneyflow`（2000 积分接口）；
- 条件选股 / 策略工作台的日线指标、海龟法则的前复权日线优先用 `ts.pro_bar`；
- 当日行情会缓存到 `data\cache\tushare_spot_YYYYMMDD.csv`，同一天重复刷新直接读本地缓存；C# 侧最近一次成功的市场快照也会写到 `data\cache\market_snapshot.json`，断网或接口限流时优先展示缓存；
- Tushare 不可用时自动回退 akshare / tkshare 免费接口，再失败才回退演示数据。

### 接入实时行情

发布版已经自带 CPython（`python/`）、`akshare` 与 `pandas`，目标机**不需要安装 Python**。打开「Python 脚本」页应看到「内置 Python 运行时就绪」。

从源码运行（`dotnet run`）时没有内置运行时，两种方式二选一：

1. 在「Python 脚本」页点「准备 / 修复 Python 依赖」：创建 `数据目录\python\.venv` 并安装依赖；
2. 让系统 PATH 里能直接运行 `python`（仅开发模式需要；发布版自带运行时）。

状态变为「就绪」后，回到市场总览刷新，或运行选股/产业链；数据来源会从「内置演示数据」切到「Python 实时行情」。

> 打包脚本会把 `%AppData%\StockNext\python\Lib\site-packages` 复制进发布目录的 `python/`，再写入 `._pth` 启用 site-packages。先运行一次 `StockNext.exe --setup-python` 准备好依赖，再执行 `build/pack.ps1` 即可得到完全自包含的发布目录。

> `tkshare` 在部分 PyPI 镜像（例如清华源）上不存在，因此安装器会先装 `akshare`，再尝试可选安装 `tkshare`。两者 A 股接口同名、字段一致，脚本自动选择可用的那个。
>
> 关于 pythonnet：Python.NET 依赖运行时动态生成程序集，官方不支持 Native AOT。本项目因此选择「内置 CPython embeddable + 子进程 JSON 桥」——同样不依赖目标机安装 Python，同时保留 AOT 发布。
>
> akshare 的东财接口有访问频率限制；被限流时脚本会返回错误信封，界面静默回退演示数据并在状态栏说明，不会卡住。

### 打包发行版

`build/pack.ps1` 一条命令产出可分发目录与 zip，默认 Native AOT：

```powershell
.\build\pack.ps1                      # AOT，产物在 dist\
.\build\pack.ps1 -Portable            # 便携版：数据存 exe\data，整目录拷走即迁移
.\build\pack.ps1 -Mode jit            # 框架依赖版（目标机需装 .NET 10 运行时）
.\build\pack.ps1 -Runtime win-arm64   # 交叉编译 ARM64
.\build\pack.ps1 -SkipZip             # 只出目录
```

产物为 `dist\StockNext-<版本>-<运行时>-<模式>[-portable]\` 与同名 `.zip`，版本号取自 `Directory.Build.props` 的 `Version`。

`-Portable` 在 exe 旁生成 `portable.txt`：程序检测到它就把配置、数据库、Python 环境、脚本与报告全部放进 `data\`，不写 `%AppData%`；删掉这个文件即回到常规模式。

## 界面一览

左侧可折叠导航：**市场总览 / 条件选股 / 策略工作台 / AI 投研 / 板块图谱 / 财报研读 / 海龟法则 / 报告中心 / Python 脚本 / 设置**，底部状态显示当前数据来源、Python 状态与版本号。

- **市场总览**：4 张 KPI 卡（指数、成交额、上涨占比、涨停家数）+ 90 日指数折线与板块净流入环图 + 强势板块 / 涨幅榜 / 跌幅榜三栏。
- **条件选股**：三行过滤表单；结果表支持列排序、筛选、行选择、单元格编辑、撤销与 CSV / Excel 导出。右上角「生成报告」把当前结果写成 Markdown。
- **策略工作台**：左侧节点调色板，中间画布，右侧检查器；上方选择/命名/保存/删除策略，底部是本次运行结果。节点会按画布顺序真正参与选股，运行后每个节点显示 Running → Done 与耗时。
- **AI 投研**：多行想法输入 + 示例；生成后右侧显示策略解读与节点摘要，左下是持久化的历史想法；「载入策略工作台」把步骤变成可拖拽的脑图并保存为新策略。
- **板块图谱**：左侧产业链列表；中间 Sankey 图 + 上中下游环节卡；右侧成分股表格。Sankey 的粒子与流向会自动跟随主题。
- **财报研读**：左侧「本地 PDF / 巨潮资讯网下载」+ 已解析财报历史；右侧标题与结论徽章、4 张 KPI 卡（营收、归母净利润、毛利率、经营现金流）、四个页签（结论与信号 / 财务指标 / 报表提取 / 研报正文）。结论页按排除项、警示项、优质企业 5 条、正面观察、董事会要点、补充信息分组展示，每条都标注书中依据。
- **海龟法则**：左侧代码、账户资金与历史分析；右侧 4 张 KPI 卡（最新收盘、N、1 个单位股数、系统1 突破价）、四个页签（交易方案 / 六大系统 / 历史回测 / 法则与原理）。回测页可切换系统1 / 系统2，显示 12 项统计、净值曲线与最近交易表。
- **报告中心**：左侧虚拟化 `ListBox` 历史报告（跨重启保留，支持类型 / 关键词筛选），右侧 Markdown 正文；支持「导出 Markdown」、单条「删除」、顶部「全部删除」（弹出 Arc 确认对话框，同时清理数据库记录与 `reports` 目录里的 Markdown 导出文件）；报告同时自动写到 `数据目录\reports`。
- **Python 脚本**：环境卡片（解释器、路径、状态徽章）、`requirements.txt` 依赖对照（已安装 / 可更新 / 缺失，可一键安装或更新）+ 脚本列表 + 右侧实时输出。
- **设置**：外观（主题 / 强调色 / 紧凑密度）、数据源（Tushare Token + 连接与积分测试）、AI 接口、Python 依赖自动安装、数据目录统计（数据库 / 报告 / 财报 / 缓存 / 日志占用）与目录入口、一键清理缓存。

## 策略脑图怎么用

1. 从左侧调色板添加节点，新节点自动接在当前选中节点之后；
2. 拖动卡片移动，拖端口连线；`Delete` 删除，`Ctrl+Z / Ctrl+Y` 撤销重做，`Shift+拖拽` 框选，滚轮/右下角控件缩放，`Fit` 适应画布；
3. 点选节点，在右侧检查器修改标题、类型与参数；
4. 「保存」把节点位置、连线与参数序列化为 JSON 写进 SQLite；下次打开从「已保存策略」下拉恢复；
5. 「运行策略」按节点顺序执行筛选，回放每个节点的运行状态，最后自动生成选股报告。

支持的节点类型：

| Kind | 作用 | 参数 |
| --- | --- | --- |
| `universe` | 股票池（当前为全部 A 股） | — |
| `sector` | 行业过滤（实时模式按东财行业成分股） | `sector` |
| `price` | 价格区间 | `min` / `max` |
| `change` | 涨跌幅区间 | `min` / `max` |
| `pe` | 动态市盈率 | `min` / `max` |
| `cap` | 总市值（亿元） | `min` / `max` |
| `turnover` | 换手率下限 | `min` |
| `volume` | 量比下限 | `min` |
| `rsi` | RSI(14) 区间 | `min` / `max` |
| `ma` | 20 日均线 | `mode` = `above` / `below` |
| `keyword` | 名称或代码包含 | `keyword` |
| `sort` | 排序字段 | `key` = `change` / `turnover` / `cap` / `pe` / `volume`，`desc` = `true` / `false` |
| `report` | 输出报告（不参与过滤） | — |

实时模式下，RSI / 均线只对排序后的前 120 只取历史数据，避免全市场逐只请求导致超时；演示模式直接使用预生成指标。

## AI 投研怎么用

1. 在「设置 → AI 接口」填 OpenAI 兼容的 Base URL、API Key 与模型（DeepSeek / 通义 / 中转站都可）；
2. 打开「AI 投研」，用一句话描述想法，或点示例；
3. 点「生成策略」：模型返回结构化节点，右侧显示策略解读，左下保存一条历史记录；
4. 点「载入策略工作台」：步骤变成可拖拽的脑图并保存为新策略，可继续加节点、改参数、运行选股、生成报告；
5. 想法变化时再生成一次即可；历史记录保留每一次提示词、解释与节点结构，随时找回。

没有配置 Key 时，本地规则解析会接管：识别行业、涨跌幅、PE、市值、换手率、量比、RSI、均线、价格、关键词等常见表达，同样生成可运行策略并保存历史。

## 财报研读怎么用

1. **本地财报**：点「选择 PDF…」或粘贴路径（文字型年报 / 半年报 / 季报 PDF），点「解析这份财报」；
2. **巨潮网下载**：输入 6 位 A 股代码 →「查询财报」列出 2015 年以来的年度 / 半年度 / 季度报告 → 点某一条的「下载并解析」；PDF 原件保存到 `数据目录\filings`；
3. 解析完成后，结果整份写入 `filings` 表（含 `analysis_json`），同时生成「财报研读」报告进入报告中心并导出 Markdown；左侧「已解析财报」可随时回看或删除。

按《手把手教你读财报》提取与检查的内容：

| 书中章节 | 提取 / 检查的项目 |
|---|---|
| 第一章 审计意见与重要提示 | 审计意见类型（标准无保留 / 带强调事项段 / 保留 / 否定 / 无法表示）、会计师事务所、审计报告日期；重要提示三项问答（资金占用、违规担保、半数以上董事无法保证）；利润分配预案（每 10 股派息、现金分红合计、占归母净利润比例） |
| 第二章 资产负债表 | 货币资金、交易性金融资产、应收票据 / 应收账款 / 应收款项融资 / 其他应收款 / 预付款项、存货、长期应收款、固定资产、在建工程、工程物资、无形资产、商誉、长期待摊费用、递延所得税资产、有息负债各科目、应付账款 / 应付票据、股本、归母净资产、未分配利润等全表提取；检查有息负债率、货币资金 / 有息负债、货币资金与短期债务匹配、存贷双高、流动比率与速动比率、生产资产占比与轻重模式、应收类资产占比、其他应收款、预付款项、存货增速 vs 营业成本增速、在建工程、商誉、长期待摊费用、非主业资产占比 |
| 第三章 利润表 | 营业总收入、营业收入、营业成本、税金及附加、销售 / 管理 / 研发 / 财务费用、其他收益、投资收益、公允价值变动、减值损失、营业利润、营业外收支、利润总额、所得税、净利润、归母净利润、少数股东损益、每股收益；检查毛利率、费用率与费用占毛利润、营业利润率、营业外收支依赖度、非经常性损益占比 |
| 第四章 现金流量表 | 销售商品、提供劳务收到的现金、购买商品支付的现金、支付给职工的现金、支付税费、经营 / 投资 / 筹资现金流净额、购建长期资产支付的现金、处置长期资产收回的现金、分配股利 / 利润或偿付利息支付的现金、现金及现金等价物净增加额与期末余额，以及补充资料里的折旧摊销合计；检查经营现金流正负与折旧摊销覆盖、净利润含金量、销售收现比、八种现金流肖像（妖精 / 老母鸡 / 蛮牛 / 奶牛 / 骗吃骗喝 / 混吃等死 / 赌徒 / 大出血）、优质企业 5 组数据、自由现金流、投资流入是否靠变卖家当、经营现金流是否依赖占用供应商资金 |
| 第五章 综合指标 | ROE（全面 / 归母 / 财报加权）、ROA、毛利率、净利率、费用率、营业利润率、成长性（营收 / 归母净利润 / 扣非 / 经营现金流）、应收账款周转率、存货周转率、固定资产周转率、总资产周转率，以及净利率 × 总资产周转率 × 权益乘数的杜邦分解 |
| 第六章 附注 / 第七章 董事会报告 | 前五名客户集中度、研发投入与占营收比例、员工总数与人均薪酬（应付职工薪酬变动 + 支付给职工的现金）、可能面对的风险与经营计划原文摘录 |
| 第八章 欺诈与反欺诈 | 存货周转率下降 + 毛利率上升（书中视为明显造假信号）、应收账款增速显著快于营收、大额资产 / 信用减值损失（洗大澡）、审计意见非标、重要提示异常等 |

结论只用于「排除企业」：出现任一排除级信号或综合分低于 55 判为「排除」，非排除但警示较多判为「需警惕」，否则为「通过初筛」；**不是买入评级**。所有金额在提取时统一换算为元（支持原表单位 元 / 千元 / 万元 / 百万元 / 亿元），库内保存原始元值，界面与报告按亿元展示。

## 海龟交易法则怎么用

1. 打开「海龟法则」，输入 6 位 A 股代码与账户资金（默认 1,000,000 元）；
2. 点「海龟法则分析」：拉取前复权日线（优先东财 `stock_zh_a_hist_em`，限流时自动改用腾讯 `stock_zh_a_hist_tx`；Python 未就绪或均失败时回退到内置演示日线并标注「演示数据」）；
3. 结果保存到 `turtle_analyses` 表并生成「海龟分析」报告；左侧历史记录可回看 / 删除。

分析内容与书中规则的对应：

- **N 与头寸单位**：N = 真实波动幅度的 20 日 Wilder 均值（首次取 20 日简单平均，之后 `N = (19 × 前日 N + 当日 TR) ÷ 20`）；1 个 N 的价格变动 = 账户净值的 1%，1 个单位股数 = 账户 1% ÷ N（按 100 股向下取整）；每条结论都给出股数、市值与 2N 风险金额；
- **系统1（短期）**：20 日突破入市、10 日反向突破退出；若上一次突破为盈利性突破，当前 20 日突破信号被忽略，改等 55 日保障性突破；
- **系统2（长期）**：55 日突破入市、20 日反向突破退出，所有 55 日突破都有效；
- **加仓与止损**：突破建第 1 个单位，之后每上涨 0.5N 加 1 个单位，最多 4 个单位；加仓后全部头寸止损上移到最新单位 − 2N；报告同时列出「双重损失」备选（0.5N 止损、回到原入市价重建）的原文说明；
- **当前状态**：用完整历史回放到最新交易日，给出两个系统当前是空仓还是持有 N 个单位、入市价、统一止损、退出线，以及下一交易日的向上触发价 / 向下突破参考价；
- **分批建仓计划**：按当前触发价列出第 1～4 单位的触发价、加仓后统一止损、每单位股数、市值与 2N 风险；
- **第十章六个海龟式系统**：ATR 通道突破（350 日均线 ± 7ATR / − 3ATR）、布林格突破（350 日均线 ± 2.5 倍标准差）、唐奇安趋势（20/10 + 350/25 EMA 过滤 + 2ATR 止损）、定时退出唐奇安趋势（80 天后退出）、双重移动均线（100/350）、三重移动均线（150/250/350），给出每个系统当前信号与读数；
- **历史回测**：系统1 / 系统2 分别给出交易次数、胜率、平均盈利 / 亏损 R、盈亏比、期望值（R）、盈利因子、累计收益、年化 CAGR、最大衰落、MAR、平均持有天数、净值曲线与最近 30 笔交易；
- **市场状态**：按近 60 个交易日涨跌幅绝对值 ≥ 8% 判为有趋势、年化波动率 ≥ 35%（或 N/股价 ≥ 2.5%）判为高波动，区分「稳定平静 / 稳定波动 / 平静的趋势 / 波动的趋势」（书第二章，趋势跟踪偏好平静的趋势）；
- **法则与原理**：完整交易系统六问题、头寸限制（单市场 4 / 高度关联 6 / 松散关联 10 / 单方向 12）、止损与退出、买强卖弱、账户规模调整、优势比率与 MAR、八种认知偏差、成功海龟四原则等原文摘录。

回测口径：只做多（A 股不能做空，空头突破仅作趋势参考）；每单位风险为建仓时净值的 1%（1N），最多 4 单位；初始止损 2N 并随加仓上移；系统1 的「上次突破盈亏」按上一笔已平仓交易是否盈利判定；权益曲线以 100 为初始净值逐日盯市计算；不计佣金、印花税与滑点。机械规则只提供概率与纪律，不预测未来，也不构成投资建议。

## 板块上下游

内置 6 条产业链，结构文件在 `src/StockNext.Data/scripts/sector_chains.json`，包含每个环节的行业名、环节说明与流向权重。界面用 `SankeyFlow` 展示三个层级：

- 上游：资源、设备、材料；
- 中游：制造、集成、关键技术；
- 下游：终端需求与应用场景。

实时模式下会按环节行业名拉取东财行业成分股（取涨幅前若干只）；拉不到时保留结构并回退演示成分股。点击「生成产业链报告」会把结构、成分股与观察要点写成 Markdown。

## 报告

- 市场复盘：指数、成交额、涨跌家数、涨停跌停、趋势读数、强势板块、涨跌幅榜、结论与风险提示；
- 选股报告：筛选条件、命中表、行业分布、重点观察与风险提示；
- 产业链报告：上下游结构、各环节说明、成分股表现与观察要点。

报告写入 SQLite 的 `reports` 表，同时导出到 `数据目录\reports\<标题>-<时间戳>.md`，可直接用 Obsidian / VS Code / Typora 打开。

## 数据目录

程序启动时自动创建本地数据目录：**从源码运行**为仓库根 `data\`；**发布版**为 exe 同目录 `data\`；exe 旁有 `portable.txt` 时也是 `exe\data`；只有目录不可写（例如装在 Program Files）才回退 `%AppData%\StockNext`。

| 路径 | 内容 |
| --- | --- |
| `README.txt` | 首次创建时生成的目录说明 |
| `config.json` | 主题、强调色、数据模式、Tushare Token、AI 接口等设置 |
| `tushare.json` | Tushare Pro Token 独立记录（与 `config.json` 同步读写） |
| `stocknext.db` | 策略、报告、运行记录、自选股、AI 想法、财报提取结果（`filings`）、海龟分析（`turtle_analyses`）（SQLite） |
| `python\` | Python 虚拟环境（开发模式使用；发布版使用 exe 旁的 `python\`） |
| `scripts\` | 内置 + 自定义脚本；内置脚本随程序版本更新，自定义脚本不会被覆盖 |
| `reports\` | 导出的 Markdown 报告 |
| `filings\` | 从巨潮网下载 / 导入的财报 PDF 原件 |
| `cache\` | `market_snapshot.json` 最近一次成功行情快照、`tushare_spot_*.csv` / `tushare_hist_*.csv` 本地缓存；可随时在设置页清理 |
| `logs\app.log` | 启动、数据库、Python、Tushare 测试、页面跳转与异常的诊断日志 |

## 配置文件

`config.json` 所有字段都可留空用默认值：

| 字段 | 默认 | 说明 |
| --- | --- | --- |
| `theme` | `dark` | `dark` / `light` / `system`（启动时解析系统主题） |
| `accent` | `green` | `green` / `neutral` / `violet` / `blue` / `amber` / `orange` / `coral` / `rose` |
| `compact` | `true` | Arc 紧凑密度 |
| `autoSetupPython` | `false` | 启动时自动创建虚拟环境并装依赖 |
| `dataMode` | `auto` | `auto` / `demo` / `tkshare`（强制实时） |
| `tushareToken` | 空 | Tushare Pro Token；同时写入 `tushare.json`，配置后优先走 Tushare |
| `refreshSeconds` | `30` | 自动刷新间隔，0 关闭 |
| `universe` | `all` | `all` / `sh` / `sz` / `cyb` / `kcb` |
| `lastStrategyId` | 空 | 最近打开的策略 |
| `aiBaseUrl` | `https://api.deepseek.com/v1` | OpenAI 兼容根地址，自动补 `/chat/completions` |
| `aiApiKey` | 空 | Bearer Key；为空时 AI 投研走本地规则 |
| `aiModel` | `deepseek-chat` | 模型名 |

## 命令行

```powershell
StockNext.exe --page reports        # 启动后直达页面：dashboard/screener/strategy/sector/ai/filing/turtle/reports/scripts/settings
StockNext.exe --report              # 生成一份市场复盘并打开报告页
StockNext.exe --run-strategy        # 载入示例策略、运行选股并生成报告（冒烟测试）
StockNext.exe --save-strategy       # 保存示例策略，验证脑图 -> JSON -> SQLite 往返
StockNext.exe --setup-python        # 后台创建虚拟环境、安装依赖并写诊断日志
StockNext.exe --ai "半导体里放量上涨、RSI 40-70 的股票"          # 生成策略并保存历史
StockNext.exe --ai "低估值银行股，市值500亿以上" --ai-apply       # 生成并直接载入策略工作台
StockNext.exe --filing "D:\docs\贵州茅台2025年年度报告.pdf"       # 解析本地财报 PDF、入库并生成财报研读报告
StockNext.exe --cninfo 600519 --cninfo-download                  # 查询巨潮网并下载首份年度报告解析（冒烟测试）
StockNext.exe --turtle 600519 --capital 1000000 --page turtle    # 按海龟交易法则分析并打开海龟法则页
StockNext.exe --tushare-test        # 读取本地 Tushare token，测试 trade_cal 与 daily_basic（2000 积分接口）
StockNext.exe --reports-clear       # 清空全部报告（数据库 + reports 目录），验证「全部删除」
StockNext.exe --reports-delete <id> # 删除指定 id 的报告（数据库 + 对应 Markdown），验证单条删除
```

这些开关也用于发布后的 AOT 冒烟测试：原生 exe 无需界面点击即可验证数据库、JSON、报告、脑图与图表链路。

## Python 脚本约定

内置脚本从 stdin 读取一个 JSON 对象，把结果作为**一行 JSON 信封**写到 stdout，日志写 stderr：

```json
{"ok": true, "message": "", "data": { ... }}
```

`data` 的结构与 C# 的 `MarketSnapshot` / `ScreenResult` / `SectorChain` 一一对应（camelCase）。C# 侧从 stdout 最后一行开始向前找 JSON，解析失败、超时或 `ok=false` 都会回退演示数据。

自定义脚本可以完全忽略这个约定——它会被当作普通 Python 程序运行，stdout/stderr 实时显示在脚本页；只要把 `.py` 放进 `数据目录\scripts` 并点击「刷新」即可。

内置脚本：

| 脚本 | 作用 |
| --- | --- |
| `market_snapshot.py` | 指数、涨跌家数、成交额、强势板块、涨跌榜 |
| `stock_screen.py` | 按策略步骤过滤全市场，输出命中个股 |
| `sector_chain.py` | 输出指定产业链的结构与成分股表现 |
| `turtle_history.py` | 拉取个股前复权日线 OHLC（东财 / 腾讯接口回退），供海龟交易法则引擎使用 |
| `_arc_common.py` | JSON 信封、tkshare/akshare 选择、RSI 与通用工具 |
| `sector_chains.json` | 产业链结构数据 |

## 工程结构

```
StockNext.slnx
Directory.Build.props        # 版本、Avalonia/Arc 版本、Native AOT 开关
Directory.Packages.props     # 中央包管理
Directory.Build.targets      # AOT 时整体保留本项目程序集
build/pack.ps1               # 一键 AOT/JIT 打包 + 内置 Python + 便携版 + zip
build/make-logo.ps1          # 生成 Assets/stocknext.png / .ico
src/
  StockNext.Data/            # 行情门面、演示数据、Python 进程桥、AI 策略服务、报告渲染、JSON source-gen
    scripts/                 # 内置 Python 脚本（随发布目录分发）
  StockNext.Storage/         # config.json、SQLite 仓储、便携路径
  StockNext/                 # Avalonia 应用：外壳、页面、ViewModel、主题、样式
    ViewModels/Pages/        # 总览 / 选股 / 策略 / AI / 板块 / 报告 / 脚本 / 设置
    Views/                   # 每个页面的 axaml + code-behind
    Theming/StockPalette.cs  # ArcDesign 令牌与强调色
```

数据流：

```
Python 脚本 ──JSON 信封──▶ StockDataService ──DTO──▶ ViewModel ──compiled binding──▶ Arc 控件
                              │ 失败/未就绪
                              └──▶ DemoData（固定种子，形状真实）
View/VM ──▶ ReportBuilder ──▶ Markdown ──▶ SQLite + reports\*.md ──▶ arc:Markdown
```

## Native AOT

本项目把 AOT 作为一等发布模式，已在 `win-x64` 上实际发布并启动验证。关键配置：

- `-p:BuildAot=true` 由 `Directory.Build.props` 折算成 `PublishAot`，避免全局属性传到所有引用项目；
- `JsonSerializerIsReflectionEnabledByDefault=true`，让 source-gen 上下文链尾的反射兜底可用；
- `IlcGenerateCompleteTypeMetadata=true`，保留 Avalonia 模板、Arc 令牌查找与 DI 需要的反射元数据；
- 本项目所有落盘 / 交换 DTO 都有 `JsonSerializerContext`（`StorageJsonContext`、`StockJsonContext`）；
- `Directory.Build.targets` 在 AOT 时整体保留 `StockNext` / `StockNext.Data` / `StockNext.Storage` 三个程序集；
- 视图全部使用 `x:DataType` 编译绑定（`AvaloniaUseCompiledBindingsByDefault=true`）。

已用原生 exe 验证：启动与主题、SQLite 建库、策略保存/恢复、脑图运行与结果表格、报告生成与 Markdown 渲染。

发布手工命令：

```powershell
dotnet publish src/StockNext/StockNext.csproj -c Release -r win-x64 --self-contained ^
  -p:BuildAot=true -p:IlcUseEnvironmentalTools=true
```

AOT 需要 Visual Studio 的「使用 C++ 的桌面开发」工具链（MSVC 链接器 + Windows SDK）。`pack.ps1` 会自己在 `C:\`、`D:\` 下查找 MSVC 与 Windows SDK 并挂好 `PATH` / `LIB` / `INCLUDE`，装在非默认盘也能直接跑。

带内置 Python 时发布目录约 289 MB（4913 个文件，其中 `python` 约 165 MB），zip 约 106 MB；加 `-NoPythonEmbed` 则约 124 MB、14 个文件。

## 已知限制

- 行情与选股依赖第三方数据源（东财 / akshare / tkshare），接口限流、字段变更或网络不可达时会回退演示数据；界面始终标注来源。
- 产业链的上下游关系来自内置结构文件，是研究框架而非官方分类；可自行编辑 `sector_chains.json` 扩展。
- 报告与选股结果只做规则筛选，不构成投资建议；交易前请复核公告、财报、复权口径与仓位风险。
- 自动刷新间隔已写入配置，当前版本主要靠手动「刷新」按钮与页面重新进入触发。
- 财报研读只支持文字型 PDF（扫描图片版无法提取文字，需先 OCR）；提取依赖版式规则，个别公司特殊版式可能漏项，关键数字请对照 PDF 原表与报告中的「报表提取」页签；规则检查是排除法初筛，不构成投资建议。
- 海龟法则的日线接口依赖东财 / 腾讯公开接口，限流或网络不可达时会回退内置演示日线并明确标注；回测不含交易成本，A 股只能做多，与书中期货双向交易不同；历史回测结果不代表未来收益。

## License

MIT
