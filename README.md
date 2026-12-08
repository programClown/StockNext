# StockNext

面向 A 股个人研究的策略选股工作台：实时行情、条件选股、可拖拽的策略脑图、AI 自然语言选股、板块上下游图谱、Markdown 研报，以及一个随程序打包、免安装的 Python 环境。

Windows · .NET 10 · Avalonia 12.2.1 · TKCode.Arc 1.3.2 · SQLite · 内置 CPython（tkshare / akshare）· Native AOT

---

## 它有什么

| 能力 | 说明 |
| --- | --- |
| 市场总览 | 上证指数 90 日走势、成交额、涨跌家数、涨停/跌停、强势板块净流入、涨跌幅榜；支持一键刷新与生成复盘报告 |
| 条件选股 | 股票池、行业、涨跌幅、PE、市值、换手率、量比、RSI、20 日均线、关键词组合过滤；结果用 Arc DataGrid 展示，可排序、筛选、导出 CSV/Excel |
| 策略脑图 | 基于 `WorkflowCanvas` 的可拖拽工作流：节点、连线、撤销/重做、框选、自动布局、缩放与小地图；每个节点可改参数，保存到 SQLite，运行后回放节点状态并生成报告 |
| 板块图谱 | 6 条产业链（半导体、新能源车、AI 算力、光伏、医药、白酒消费），用 `SankeyFlow` 展示上游 → 中游 → 下游的流向，附环节说明与成分股表现 |
| 报告中心 | 市场复盘 / 选股报告 / 产业链报告自动写入 SQLite 并导出 Markdown；`arc:Markdown` 直接渲染标题、表格、引用与风险提示 |
| AI 投研 | 用一句中文描述想法，AI（或本地规则）把它拆成行业、涨跌幅、PE、市值、RSI、均线等节点；生成结果与历史保存到 SQLite，一键载入脑图继续修改、运行 |
| Python 脚本 | 发布版自带 CPython 与 akshare / pandas，目标机无需安装 Python；对照 `requirements.txt` 可视化显示已安装 / 可更新 / 缺失的库，可一键安装或更新；列出内置与自定义脚本，运行日志实时滚动 |
| 明暗主题 | 深色 / 浅色 / 跟随系统；8 套 Arc 强调色；标题栏 `ThemeSwitcher` 一点全局换肤，选择写回 `config.json` |
| 演示数据 | Python 未就绪、上游限流或断网时自动回退到内置演示数据，所有页面仍可完整操作，来源会明确标注 |

界面全部由 TKCode.Arc 组件搭成：`ArcWindow` / `TitleBar` / `Sidebar` 做外壳，`MetricCard`、`LineChart`、`DonutChart`、`SankeyFlow`、`DataGrid`、`WorkflowCanvas`、`Markdown`、`Input`、`Select`、`Switch`、`Badge`、`SegmentedControl`、`SettingsPage` 做内容。颜色、圆角、字号只走 ArcDesign 令牌，不硬编码色值。

## 快速开始

需要 Windows 10/11 与 .NET 10 SDK。

```powershell
dotnet build StockNext.slnx -c Debug
dotnet run --project src/StockNext
```

首次启动会：

1. 在 `%AppData%\StockNext` 建立数据目录与 SQLite 数据库；
2. 把内置 Python 脚本复制到 `%AppData%\StockNext\scripts`；
3. 优先使用发布目录里的 `python`（内置 CPython），没有时再探测本机 Python；都没有时以演示数据运行，界面完全可用。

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

左侧可折叠导航：**市场总览 / 条件选股 / 策略工作台 / AI 投研 / 板块图谱 / 报告中心 / Python 脚本 / 设置**，底部状态显示当前数据来源、Python 状态与版本号。

- **市场总览**：4 张 KPI 卡（指数、成交额、上涨占比、涨停家数）+ 90 日指数折线与板块净流入环图 + 强势板块 / 涨幅榜 / 跌幅榜三栏。
- **条件选股**：三行过滤表单；结果表支持列排序、筛选、行选择、单元格编辑、撤销与 CSV / Excel 导出。右上角「生成报告」把当前结果写成 Markdown。
- **策略工作台**：左侧节点调色板，中间画布，右侧检查器；上方选择/命名/保存/删除策略，底部是本次运行结果。节点会按画布顺序真正参与选股，运行后每个节点显示 Running → Done 与耗时。
- **AI 投研**：多行想法输入 + 示例；生成后右侧显示策略解读与节点摘要，左下是持久化的历史想法；「载入策略工作台」把步骤变成可拖拽的脑图并保存为新策略。
- **板块图谱**：左侧产业链列表；中间 Sankey 图 + 上中下游环节卡；右侧成分股表格。Sankey 的粒子与流向会自动跟随主题。
- **报告中心**：左侧历史报告（跨重启保留），右侧 Markdown 正文；支持导出与删除，报告同时自动写到 `数据目录\reports`。
- **Python 脚本**：环境卡片（解释器、路径、状态徽章）、`requirements.txt` 依赖对照（已安装 / 可更新 / 缺失，可一键安装或更新）+ 脚本列表 + 右侧实时输出。
- **设置**：外观（主题 / 强调色 / 紧凑密度）、数据源、AI 接口、Python 依赖自动安装、数据/脚本/报告目录入口。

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

默认 `%AppData%\StockNext`；exe 旁有 `portable.txt` 时改为 `exe\data`。

| 路径 | 内容 |
| --- | --- |
| `config.json` | 主题、强调色、数据模式、Python 路径等 |
| `stocknext.db` | 策略、报告、运行记录、自选股（SQLite） |
| `python\.venv` | Python 虚拟环境 |
| `scripts\` | 内置 + 自定义脚本；内置脚本随程序版本更新，自定义脚本不会被覆盖 |
| `reports\` | 导出的 Markdown 报告 |
| `bootstrap.log` | 启动、数据库、Python、页面跳转与异常的诊断日志 |

## 配置文件

`config.json` 所有字段都可留空用默认值：

| 字段 | 默认 | 说明 |
| --- | --- | --- |
| `theme` | `dark` | `dark` / `light` / `system`（启动时解析系统主题） |
| `accent` | `green` | `green` / `neutral` / `violet` / `blue` / `amber` / `orange` / `coral` / `rose` |
| `compact` | `true` | Arc 紧凑密度 |
| `autoSetupPython` | `false` | 启动时自动创建虚拟环境并装依赖 |
| `dataMode` | `auto` | `auto` / `demo` / `tkshare`（强制实时） |
| `refreshSeconds` | `30` | 自动刷新间隔，0 关闭 |
| `universe` | `all` | `all` / `sh` / `sz` / `cyb` / `kcb` |
| `lastStrategyId` | 空 | 最近打开的策略 |
| `aiBaseUrl` | `https://api.deepseek.com/v1` | OpenAI 兼容根地址，自动补 `/chat/completions` |
| `aiApiKey` | 空 | Bearer Key；为空时 AI 投研走本地规则 |
| `aiModel` | `deepseek-chat` | 模型名 |

## 命令行

```powershell
StockNext.exe --page reports        # 启动后直达页面：dashboard/screener/strategy/sector/reports/scripts/settings
StockNext.exe --report              # 生成一份市场复盘并打开报告页
StockNext.exe --run-strategy        # 载入示例策略、运行选股并生成报告（冒烟测试）
StockNext.exe --save-strategy       # 保存示例策略，验证脑图 -> JSON -> SQLite 往返
StockNext.exe --setup-python        # 后台创建虚拟环境、安装依赖并写诊断日志
StockNext.exe --ai "半导体里放量上涨、RSI 40-70 的股票"          # 生成策略并保存历史
StockNext.exe --ai "低估值银行股，市值500亿以上" --ai-apply       # 生成并直接载入策略工作台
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

带内置 Python 时发布目录约 278 MB（4912 个文件，其中 `python` 约 165 MB），zip 约 110 MB；加 `-NoPythonEmbed` 则为约 112 MB、13 个文件。

## 已知限制

- 行情与选股依赖第三方数据源（东财 / akshare / tkshare），接口限流、字段变更或网络不可达时会回退演示数据；界面始终标注来源。
- 产业链的上下游关系来自内置结构文件，是研究框架而非官方分类；可自行编辑 `sector_chains.json` 扩展。
- 报告与选股结果只做规则筛选，不构成投资建议；交易前请复核公告、财报、复权口径与仓位风险。
- 自动刷新间隔已写入配置，当前版本主要靠手动「刷新」按钮与页面重新进入触发。

## License

MIT
