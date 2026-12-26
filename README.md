# StockNext

面向 A 股个人研究的策略选股工作台：实时行情（Tushare Pro 优先，akshare / tkshare 兜底）、条件选股、可拖拽的策略脑图、AI 自然语言选股、板块上下游图谱、按《手把手教你读财报》逐项提取与排雷的财报研读、按《海龟交易法则》分析个股的海龟法则、Markdown 研报，以及一个随程序打包、免安装的 Python 环境。

## 快速开始

```powershell
dotnet build StockNext.slnx -c Debug
dotnet run --project src/StockNext
```

首次启动会：

1. 在数据目录创建 `data\` 文件夹（开发模式为仓库根 `data\`，发布版为 exe 同目录 `data\`）与 SQLite 数据库；
2. 在 `data\` 下建立 `reports\`、`filings\`、`cache\`、`logs\` 等子目录，并写一份 `README.txt` 说明每个文件 / 文件夹的用途；
3. Python 脚本不再复制到 `data\scripts\`：统一从程序目录的 `scripts\` 运行（源码在仓库根目录 `scripts\`，构建 / 发布时复制到输出目录）；
4. 优先使用发布目录里的 `python`（内置 CPython），没有时再探测本机 Python；都没有时界面提示「Python 未就绪」，不会回退演示数据。

### 接入 Tushare Pro（推荐）

在「设置 → 数据源 → Tushare Token」粘贴 token 并点「测试 Tushare 连接与积分」，再点「保存设置」。token 会同时写入：

- `data\tushare.json`（独立记录，方便备份 / 查看；`config.json` 被重置时也能自动恢复）；
- `data\config.json`（应用设置）。

配置后：

- 行情快照用 `tushare daily + daily_basic + stock_basic` 拼全市场，再用**腾讯实时行情**覆盖价格、涨跌、成交额、换手率、量比、PE/PB 与市值（盘中读数不再是上一交易日收盘）；腾讯不可用时保留 Tushare 日线快照。指数走势用 `index_daily` 并在末尾并入腾讯的当日指数实时点，指数读数 / 涨跌幅取腾讯实时行情；主力净流入用 `moneyflow`（2000 积分接口）；
- 条件选股 / 策略工作台的日线指标、海龟法则的前复权日线优先用 `ts.pro_bar`；
- 当日行情会缓存到 `data\cache\tushare_spot_YYYYMMDD.csv`（仅作日线底表），同一天重复刷新读本地日线缓存后再叠加腾讯实时行情；不再保存 / 使用 `market_snapshot.json` 历史行情回退；
- 未配置 Tushare Token 或 Tushare 不可用时，自动改用**新浪实时行情**（全市场分页，不经过东财 push2 限流）与腾讯实时指数，再回退 akshare / tkshare；全部不可用时直接提示失败原因，不回退演示数据。`build/pack.ps1` 每次打包会把仓库 `data\config.json` 与 `data\tushare.json` 带入 `dist\...\data\`（分发前请删除这两个含 Token 的文件）。

### 接入实时行情

发布版已经自带 CPython（`python/`）、`akshare` 与 `pandas`，目标机**不需要安装 Python**。打开「Python 脚本」页应看到「内置 Python 运行时就绪」。

从源码运行（`dotnet run`）时没有内置运行时，两种方式二选一：

1. 在「Python 脚本」页点「准备 / 修复 Python 依赖」：创建 `数据目录\python\.venv` 并安装依赖；
2. 让系统 PATH 里能直接运行 `python`（仅开发模式需要；发布版自带运行时）。

状态变为「就绪」后，回到市场总览刷新，或运行选股/产业链；数据来源会从「未就绪」切到「实时」。

> 打包脚本会把 `%AppData%\StockNext\python\Lib\site-packages` 复制进发布目录的 `python/`，再写入 `._pth` 启用 site-packages。先运行一次 `StockNext.exe --setup-python` 准备好依赖，再执行 `build/pack.ps1` 即可得到完全自包含的发布目录。

> `tkshare` 在部分 PyPI 镜像（例如清华源）上不存在，因此安装器会先装 `akshare`，再尝试可选安装 `tkshare`。两者 A 股接口同名、字段一致，脚本自动选择可用的那个。
>
> 关于 pythonnet：Python.NET 依赖运行时动态生成程序集，官方不支持 Native AOT。本项目因此选择「内置 CPython embeddable + 子进程 JSON 桥」——同样不依赖目标机安装 Python，同时保留 AOT 发布。
>
> akshare 的东财接口有访问频率限制；被限流时脚本会返回错误信封，界面在状态栏说明失败原因并保留空结果（不回退演示数据），不会卡住。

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

左侧可折叠导航：**市场总览 / 条件选股 / 策略工作台 / AI 投研 / 板块图谱 / 资金流向 / 财报研读 / 海龟法则 / 个股档案 / 报告中心 / Python 脚本 / 设置**，底部状态显示当前数据来源、Python 状态与版本号。

- **市场总览**：4 张 KPI 卡（指数、成交额、上涨占比、涨停家数）+ 90 日指数折线与板块净流入环图 + 强势板块 / 涨幅榜 / 跌幅榜三栏。
- **条件选股**：过滤表单可「收起条件 / 展开条件」，收起后结果表占满剩余高度；结果表支持列排序、筛选、行选择、单元格编辑、撤销与 CSV / Excel 导出。右上角「生成报告」把当前结果写成 Markdown。可叠加形态条件：距历史高点回撤 ≥ %、历史分位 ≤ %、当前连涨 / 连跌 ≥ n 天、横盘 ≥ n 天，以及「近 n 年低位（年数 + 区间分位上限）」。
- **策略工作台**：左侧节点调色板，中间画布，右侧检查器；上方选择/命名/保存/删除策略，底部是本次运行结果。节点会按画布顺序真正参与选股，运行后每个节点显示 Running → Done 与耗时。
- **AI 投研**：页头可一键切换 DeepSeek API / CC Switch · OpenCode Go；左右两栏与左下历史区均可用 GridSplitter 拖动调整；生成后右侧显示策略解读与节点摘要，左下是持久化的历史想法；「载入策略工作台」把步骤变成可拖拽的脑图并保存为新策略。
- **板块图谱**：左侧产业链列表；中间 Sankey 图 + 上中下游环节卡；右侧成分股表格。Sankey 的粒子与流向会自动跟随主题。
- **资金流向**：页头显示数据来源、数据时间与自动刷新状态；「交易时段自动刷新」开关默认开启（交易日 09:15–11:35 / 12:55–15:05 每 60 秒刷新，离开页面自动停止），也可「立即刷新」。总览为全市场流入 / 流出 / 净流入 / 主力净流入与净流入、净流出板块 TOP 10 条形图 + 板块资金流表；点击任一板块进入详情，显示该板块净流入 / 净流出前 N 名个股条形图与成分股表（同一套流入红 / 流出绿与金额显示）。「舆论与政策分析」页签：分析对象可为全市场或当前板块，抓取过去 7 天（含今天）宏观政策、市场与板块资讯，输出舆论情绪、宏观政策分析、市场主线与热点、资金面解读、风险提示与重点出处，每条出处和资讯都可「打开原文 ↗」跳转浏览器。
- **财报研读**：左侧是「单财报研读 / 近 N 年环比」功能导航 +「已解析财报（抽屉）/ 财报原件目录」；切到单财报研读时下方显示本地 PDF 与巨潮下载，切到近 N 年环比时右面板显示年度趋势。已解析财报以右侧抽屉呈现，可按初筛评级（全部 / 通过初筛 / 需警惕 / 排除）筛选。右侧为标题与结论徽章、4 张 KPI 卡（营收、归母净利润、毛利率、经营现金流）、四个页签（结论与信号 / 财务指标 / 报表提取 / 研报正文）。结论页按排除项、警示项、优质企业 5 条、正面观察、董事会要点、补充信息分组展示，每条都标注书中依据。**近 N 年环比**不解析 PDF 也能用：可改股票代码与近 N 年（1–10），展示年复合指标卡、规则判断、4 张趋势/环比/盈利能力/现金流图表（可「弹出详细查看」放大）、规模与现金流、资产结构、盈利能力与质量三张表，每次计算自动生成一份「财报近 N 年环比」报告。
- **海龟法则**：左侧代码与账户资金，左下是股票实时数据面板（最新收盘、N、1 个单位股数、系统1 突破价）；右侧全部留给四个页签（交易方案 / 六大系统 / 历史回测 / 法则与原理）。回测页可切换系统1 / 系统2，显示 12 项统计、净值曲线与最近交易表。每次分析都重新取数、不保存历史结果。
- **个股档案**：左侧代码与形态阈值（连涨连跌 ≥ n 天、横盘 ≥ n 天与振幅、低位横盘 ≥ n 月与振幅、近 n 年低位）；右侧顶部是一行紧凑的关键数字条（最新收盘、历史最低收盘、历史最高收盘、历史收盘分位），把主要面积留给 F10 表格与区间数据；四个页签（F10 简况 / 高低点与区间 / 连涨连跌 / 横盘与低位）。F10 表格占满页签、结论放底部；「连涨连跌 / 横盘与低位」页签带**区间收盘曲线**，点击表格任一行切换区间，点「弹出查看」在居中小窗里放大查看曲线；「高低点与区间」含近 n 年股价低位表、最近 120 日收盘曲线与成交密集区表格，可导出 CSV / Excel 并自动生成「个股档案」报告。每次分析都重新取数、不保存历史档案。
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

| Kind         | 作用                                 | 参数                                                                                                 |
| ------------ | ------------------------------------ | ---------------------------------------------------------------------------------------------------- |
| `universe` | 股票池（当前为全部 A 股）            | —                                                                                                   |
| `sector`   | 行业过滤（实时模式按东财行业成分股） | `sector`                                                                                           |
| `price`    | 价格区间                             | `min` / `max`                                                                                    |
| `change`   | 涨跌幅区间                           | `min` / `max`                                                                                    |
| `pe`       | 动态市盈率                           | `min` / `max`                                                                                    |
| `cap`      | 总市值（亿元）                       | `min` / `max`                                                                                    |
| `turnover` | 换手率下限                           | `min`                                                                                              |
| `volume`   | 量比下限                             | `min`                                                                                              |
| `rsi`      | RSI(14) 区间                         | `min` / `max`                                                                                    |
| `ma`       | 20 日均线                            | `mode` = `above` / `below`                                                                     |
| `drawdown` | 距历史高点回撤                       | `min`（%）                                                                                         |
| `lowpos`   | 历史区间分位（0 最低 / 100 最高）    | `max`（%）                                                                                         |
| `streak`   | 当前连续上涨 / 下跌                  | `mode` = `up` / `down`，`min` = 天数                                                         |
| `flat`     | 近期横盘（收盘振幅 ≤ 阈值）         | `days` = 最少天数，`amp` = 最大振幅（%）                                                         |
| `lowbase`  | 低位横盘（低位 + 窄幅 + 持续数月）   | `months` = 最少月数，`amp` = 最大振幅（%）                                                       |
| `newhigh`  | 创 N 日新高 / 新低                   | `days` = 统计天数，`mode` = `high` / `low`                                                   |
| `yearlow`  | 近 n 年股价低位                      | `years` = 年数，`pct` = 区间分位上限（%）                                                        |
| `keyword`  | 名称或代码包含                       | `keyword`                                                                                          |
| `sort`     | 排序字段                             | `key` = `change` / `turnover` / `cap` / `pe` / `volume`，`desc` = `true` / `false` |
| `report`   | 输出报告（不参与过滤）               | —                                                                                                   |

实时模式下，RSI / 均线 / 回撤 / 分位 / 连续涨跌 / 横盘 / 低位横盘 / 新高新低 / 近 n 年低位需要历史日线，只对排序后的前 120 只取数据，避免全市场逐只请求导致超时；取不到历史数据的标的在技术类条件中按通过处理（不误杀）；演示模式直接使用内置演示日线。工作台右上角「低位横盘示例」可一键装入「历史低分位 → 低位横盘 → 连涨确认 → 排序 → 报告」示例策略。

## AI 投研怎么用

1. 在「设置 → AI 接口」选择接口并填写配置：DeepSeek（OpenAI 兼容 `/chat/completions`）或 CC Switch · OpenCode Go（Anthropic Messages `/v1/messages`，默认 `http://127.0.0.1:15721`；Key 留空自动读取本机 `~/.claude/settings.json` 的 `ANTHROPIC_AUTH_TOKEN`），点「测试 AI 接口」可验证；
2. 打开「AI 投研」，在页头切换接口（DeepSeek API / CC Switch · OpenCode Go），用一句话描述想法，或点示例；
3. 点「生成策略」：模型返回结构化节点，右侧显示策略解读，左下保存一条历史记录；
4. 点「载入策略工作台」：步骤变成可拖拽的脑图并保存为新策略，可继续加节点、改参数、运行选股、生成报告；
5. 想法变化时再生成一次即可；历史记录保留每一次提示词、解释与节点结构，随时找回。

没有配置 Key 时，本地规则解析会接管：识别行业、涨跌幅、PE、市值、换手率、量比、RSI、均线、价格、关键词等常见表达，同样生成可运行策略并保存历史。

## 板块上下游

内置 8 条产业链（半导体、新能源车、AI 算力、光伏、医药、白酒消费、机器人、军工），结构文件在仓库根目录 `scripts/sector_chains.json`，包含每个环节的行业名、环节说明与流向权重。界面用 `SankeyFlow` 展示三个层级：

- 上游：资源、设备、材料；
- 中游：制造、集成、关键技术；
- 下游：终端需求与应用场景。

实时模式下会按环节行业名拉取东财行业成分股；拉不到时保留产业链结构并显示空成分股与失败原因（不回退演示成分股）。点击「生成产业链报告」会把结构、成分股与观察要点写成 Markdown。

## 报告

- 市场复盘：指数、成交额、涨跌家数、涨停跌停、趋势读数、强势板块、涨跌幅榜、结论与风险提示；
- 选股报告：筛选条件、命中表、行业分布、重点观察与风险提示；
- 产业链报告：上下游结构、各环节说明、成分股表现与观察要点；
- 财报近 N 年环比报告：数据来源与区间、规则判断、规模与现金流逐年环比、资产结构逐年环比、盈利能力与质量、N 年累计与年复合增长率（CAGR）及口径说明；
- 个股档案报告：F10 简况、历史高低点与当前位置、区间表现与波动、连续上涨 / 下跌区间、横盘区间、低位横盘区间、成交密集区与计算口径。

报告写入 SQLite 的 `reports` 表，同时导出到 `数据目录\reports\<标题>-<时间戳>.md`，可直接用 Obsidian / VS Code / Typora 打开。

## 数据目录

程序启动时自动创建本地数据目录：**从源码运行**为仓库根 `data\`；**发布版**为 exe 同目录 `data\`；exe 旁有 `portable.txt` 时也是 `exe\data`；只有目录不可写（例如装在 Program Files）才回退 `%AppData%\StockNext`。

| 路径             | 内容                                                                                                                                |
| ---------------- | ----------------------------------------------------------------------------------------------------------------------------------- |
| `README.txt`   | 首次创建时生成的目录说明                                                                                                            |
| `config.json`  | 主题、强调色、Tushare Token、AI 接口等设置                                                                                          |
| `tushare.json` | Tushare Pro Token 独立记录（与 `config.json` 同步读写）                                                                           |
| `stocknext.db` | 策略、报告、运行记录、自选股、AI 想法、财报提取结果（`filings`）（SQLite）；海龟 / 个股档案的历史结果不再保存，旧表记录启动时清空 |
| `python\`      | Python 虚拟环境（开发模式使用；发布版使用 exe 旁的 `python\`）                                                                    |
| `cache\`       | `tushare_spot_*.csv` / `tushare_hist_*.csv` 等 Python 本地数据缓存（不含历史分析结果）；可随时在设置页清理                      |
| `filings\`     | 从巨潮网下载 / 导入的财报 PDF 原件                                                                                                  |
| `reports\`     | 导出的 Markdown 报告                                                                                                                |
| `logs\app.log` | 启动、数据库、Python、Tushare 测试、页面跳转与异常的诊断日志                                                                        |

## 配置文件

`config.json` 所有字段都可留空用默认值：

| 字段                | 默认                            | 说明                                                                                            |
| ------------------- | ------------------------------- | ----------------------------------------------------------------------------------------------- |
| `theme`           | `dark`                        | `dark` / `light` / `system`（启动时解析系统主题）                                         |
| `accent`          | `green`                       | `green` / `neutral` / `violet` / `blue` / `amber` / `orange` / `coral` / `rose` |
| `compact`         | `true`                        | Arc 紧凑密度                                                                                    |
| `autoSetupPython` | `false`                       | 启动时自动创建虚拟环境并装依赖                                                                  |
| `dataMode`        | `auto`                        | 旧版兼容字段，已忽略：现在始终使用实时数据，不再有演示模式                                      |
| `tushareToken`    | 空                              | Tushare Pro Token；同时写入 `tushare.json`，配置后优先走 Tushare                              |
| `refreshSeconds`  | `30`                          | 自动刷新间隔，0 关闭                                                                            |
| `universe`        | `all`                         | `all` / `sh` / `sz` / `cyb` / `kcb`                                                   |
| `lastStrategyId`  | 空                              | 最近打开的策略                                                                                  |
| `aiProvider`      | `deepseek`                    | `deepseek`（OpenAI 兼容）或 `ccswitch`（CC Switch 转接 OpenCode Go，Anthropic Messages）    |
| `aiBaseUrl`       | `https://api.deepseek.com/v1` | DeepSeek 根地址，自动补 `/chat/completions`                                                   |
| `aiApiKey`        | 空                              | DeepSeek Key；为空时走本地规则                                                                  |
| `aiModel`         | `deepseek-chat`               | DeepSeek 模型名                                                                                 |
| `ccSwitchBaseUrl` | `http://127.0.0.1:15721`      | CC Switch 本机代理地址，自动补 `/v1/messages`                                                 |
| `ccSwitchModel`   | `deepseek-v4.1-flash`         | OpenCode Go 模型                                                                                |
| `ccSwitchApiKey`  | 空                              | 留空时自动读取本机 `~/.claude/settings.json` 的 `ANTHROPIC_AUTH_TOKEN`                      |

## 命令行

```powershell
StockNext.exe --page reports        # 启动后直达页面：dashboard/screener/strategy/sector/ai/filing/turtle/profile/reports/scripts/settings
StockNext.exe --ai-test             # 测试当前 AI 接口（可加 --ai-provider ccswitch|deepseek 临时覆盖，不写盘）
StockNext.exe --report              # 生成一份市场复盘并打开报告页
StockNext.exe --run-strategy        # 载入示例策略、运行选股并生成报告（冒烟测试）
StockNext.exe --save-strategy       # 保存示例策略，验证脑图 -> JSON -> SQLite 往返
StockNext.exe --setup-python        # 后台创建虚拟环境、安装依赖并写诊断日志
StockNext.exe --ai "半导体里放量上涨、RSI 40-70 的股票"          # 生成策略并保存历史
StockNext.exe --ai "低估值银行股，市值500亿以上" --ai-apply       # 生成并直接载入策略工作台
StockNext.exe --filing "D:\docs\贵州茅台2025年年度报告.pdf"       # 解析本地财报 PDF、入库并生成财报研读报告
StockNext.exe --cninfo 600519 --cninfo-download                  # 查询巨潮网并下载首份年度报告解析（冒烟测试）
StockNext.exe --filing-yoy 600519 --years 5                     # 拉取年度财报数据计算近 5 年环比并生成报告（冒烟测试）
StockNext.exe --fund-flow --fund-analyze                           # 拉取资金流向并跑一次舆论与政策分析（冒烟测试）
StockNext.exe --market-news                                       # 抓取过去一周资讯并记录条数（冒烟测试）
StockNext.exe --turtle 600519 --capital 1000000 --page turtle    # 按海龟交易法则分析并打开海龟法则页
StockNext.exe --profile 600519      # 个股档案：F10 简况 + 历史高低点 / 连涨连跌 / 横盘 / 低位横盘并入库、生成报告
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

`data` 的结构与 C# 的 `MarketSnapshot` / `ScreenResult` / `SectorChain` 一一对应（camelCase）。C# 侧从 stdout 最后一行开始向前找 JSON，解析失败、超时或 `ok=false` 时返回 `Source=unavailable` 与失败原因（界面显示提示与空结果，不回退演示数据）。

自定义脚本可以完全忽略这个约定——它会被当作普通 Python 程序运行，stdout/stderr 实时显示在脚本页；只要把 `.py` 放进程序目录的 `scripts\`（发布版为 `exe\scripts\`，开发模式为输出目录 `scripts\`）并点击「刷新」即可。

内置脚本：

| 脚本                   | 作用                                                                                                                                                                                                           |
| ---------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `market_snapshot.py` | 指数、涨跌家数、成交额、强势板块、涨跌榜                                                                                                                                                                       |
| `stock_screen.py`    | 按策略步骤过滤全市场，输出命中个股                                                                                                                                                                             |
| `sector_chain.py`    | 输出指定产业链的结构与成分股表现                                                                                                                                                                               |
| `turtle_history.py`  | 拉取个股前复权日线 OHLC（Tushare → 东财 / 腾讯回退），供海龟交易法则与个股档案引擎使用                                                                                                                        |
| `stock_profile.py`   | 拉取个股 F10 简况（Tushare `stock_basic` / `daily_basic` / `stock_company`，回退 akshare），不做本地缓存，每次重新拉取                                                                                   |
| `filing_yoy.py`      | 拉取个股最近 N+1 个年度（12-31）财报数据（Tushare `income` / `balancesheet` / `cashflow` / `fina_indicator`，回退新浪财经财务摘要），供财报研读的 N 年环比使用                                         |
| `fund_flow.py`       | 全市场个股资金流（新浪财经 `MoneyFlow.ssl_bkzj_ssggzj`，盘中实时）按 Tushare 行业聚合为板块资金流；行业分类来自 Tushare `stock_basic`（本地缓存 7 天），失败时回退 Tushare `moneyflow`（最近交易日盘后） |
| `market_news.py`     | 过去一周（含今天）财经舆论 / 宏观政策 / 板块新闻：新浪财经滚动新闻 + 东方财富搜索（默认 7 天，可带关注板块），每条带原文链接、来源、摘要与分类                                                                 |
| `_arc_common.py`     | JSON 信封、tkshare/akshare 选择、RSI 与通用工具                                                                                                                                                                |
| `sector_chains.json` | 产业链结构数据                                                                                                                                                                                                 |

## 工程结构

```
StockNext.slnx
Directory.Build.props        # 版本、Avalonia/Arc 版本、Native AOT 开关
Directory.Packages.props     # 中央包管理
Directory.Build.targets      # AOT 时整体保留本项目程序集
build/pack.ps1               # 一键 AOT/JIT 打包 + 内置 Python + 便携版 + zip
build/make-logo.ps1          # 生成 Assets/stocknext.png / .ico
scripts/                     # Python 行情脚本（仓库根目录，随项目版本管理；构建时复制到输出目录 scripts\，发布版为 exe\scripts）
  _arc_common.py             # JSON 信封、实时行情 / 腾讯 / 新浪 / Tushare 适配、RSI 等通用工具
  market_snapshot.py         # 市场总览快照（指数、涨跌家数、成交额、板块、涨跌榜）
  stock_screen.py            # 条件选股与形态选股
  sector_chain.py            # 产业链结构与实时成分股
  turtle_history.py          # 个股前复权日线
  stock_profile.py           # 个股 F10 简况
  filing_yoy.py              # 年度财报数据（近 N 年环比）
  fund_flow.py               # 板块与个股资金流向
  market_news.py             # 过去一周资讯与宏观政策
  sector_chains.json         # 产业链结构定义
  requirements.txt           # Python 依赖
src/
  StockNext.Data/            # 行情门面、实时数据校验、Python 进程桥、AI 策略服务、报告渲染、JSON source-gen
  StockNext.Storage/         # config.json、SQLite 仓储、便携路径
  StockNext/                 # Avalonia 应用：外壳、页面、ViewModel、主题、样式
    ViewModels/Pages/        # 总览 / 选股 / 策略 / AI / 板块 / 报告 / 脚本 / 设置 / 财报 / 海龟 / 个股档案
    Views/                   # 每个页面的 axaml + code-behind
    Theming/StockPalette.cs  # ArcDesign 令牌与强调色
```

> `data\` 是运行时数据目录（已 gitignore）；`docs\` 与从素材生成的读书笔记（放在 `data\cache\knowledge\`，可随时清理重建）不属于工程项目内容。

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
