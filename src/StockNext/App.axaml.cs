using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using StockNext.Data;
using StockNext.Data.Services;
using StockNext.Services;
using StockNext.Storage;
using StockNext.Storage.Sqlite;
using StockNext.Theming;
using StockNext.ViewModels;
using StockNext.ViewModels.Pages;

namespace StockNext;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        var services = new ServiceCollection();
        services.AddStockStorage();
        services.AddStockData();
        services.AddSingleton<ReportService>();

        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<ScreenerViewModel>();
        services.AddSingleton<StrategyViewModel>();
        services.AddSingleton<SectorViewModel>();
        services.AddSingleton<AiViewModel>();
        services.AddSingleton<ReportsViewModel>();
        services.AddSingleton<ScriptsViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<FilingViewModel>();
        services.AddSingleton<TurtleViewModel>();
        services.AddSingleton<ProfileViewModel>();
        services.AddSingleton<MoneyFlowViewModel>();
        services.AddSingleton<MainViewModel>();

        Services = services.BuildServiceProvider();

        // 先读 config.json 再创建窗口：首帧就是用户上次选的主题与强调色。
        var configStore = Services.GetRequiredService<IConfigStore>();
        var config = configStore.LoadAsync().GetAwaiter().GetResult();
        StockPalette.Apply(config.Theme, config.Accent, config.Compact);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new Views.MainWindow();

        _ = BootstrapAsync();
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>数据库、脚本目录与 Python 探测放到后台，不阻塞首帧。</summary>
    private static async Task BootstrapAsync()
    {
        try
        {
            AppLog.Write("bootstrap start");
            var database = Services.GetRequiredService<StockDatabase>();
            await database.InitializeAsync().ConfigureAwait(false);
            AppLog.Write("database ready");

            var data = Services.GetRequiredService<IStockDataService>();
            await data.InitializeAsync().ConfigureAwait(false);
            AppLog.Write($"data ready python={data.Python.Status.IsReady} found={data.Python.Status.PythonFound}");

            var config = Services.GetRequiredService<IConfigStore>().Current;
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--setup-python") >= 0)
            {
                try
                {
                    var progress = new Progress<string>(line => AppLog.Write("py " + line));
                    var status = await data.Python.SetupAsync(progress).ConfigureAwait(false);
                    AppLog.Write($"python setup result ready={status.IsReady} {status.Message}");
                }
                catch (Exception ex)
                {
                    AppLog.Write("python setup failed " + ex);
                }
            }

            if (config.AutoSetupPython && data.Python.Status is { PythonFound: true, IsReady: false })
            {
                try
                {
                    await data.Python.SetupAsync().ConfigureAwait(false);
                    AppLog.Write("python setup done");
                }
                catch (Exception ex)
                {
                    // 自动安装失败不弹窗；脚本页仍可手动重试。
                    AppLog.Write("python setup failed " + ex.Message);
                }
            }

            var main = Services.GetRequiredService<MainViewModel>();
            await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                main.RefreshStatus();
                await main.Dashboard.ActivateAsync();
                main.MarkPageLoaded("dashboard");
            });

            var args = Environment.GetCommandLineArgs();

            // AI 接口临时覆盖（不写盘）：--ai-provider ccswitch|deepseek，便于冒烟验证切换。
            var aiProviderArg = Array.IndexOf(args, "--ai-provider");
            if (aiProviderArg >= 0 && aiProviderArg + 1 < args.Length)
            {
                var cfg = Services.GetRequiredService<IConfigStore>().Current;
                cfg.AiProvider = args[aiProviderArg + 1];
                AppLog.Write($"ai provider override {cfg.AiProvider}");
            }

            // AI 接口连通性冒烟：--ai-test 用当前生效的接口发一句测试请求。
            if (Array.IndexOf(args, "--ai-test") >= 0)
            {
                var aiService = Services.GetRequiredService<IAiStrategyService>();
                var (ok, message) = await aiService.TestAsync().ConfigureAwait(false);
                AppLog.Write($"ai test ok={ok} {message}");
            }

            // 自然语言冒烟：--ai "半导体里放量的股票" 生成并载入策略。
            var aiIndex = Array.IndexOf(args, "--ai");
            if (aiIndex >= 0 && aiIndex + 1 < args.Length)
            {
                var ai = Services.GetRequiredService<AiViewModel>();
                var prompt = args[aiIndex + 1];
                var apply = Array.IndexOf(args, "--ai-apply") >= 0;
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    await ai.ActivateAsync();
                    ai.Prompt = prompt;
                    await ai.GenerateCommand.ExecuteAsync(null);
                    if (apply)
                        await ai.ApplyPlanCommand.ExecuteAsync(null);
                });
                AppLog.Write($"ai plan generated prompt={prompt} apply={apply} source={ai.SourceText} summary={ai.PlanSummary.Replace('\n', ' ')}");
            }

            // Tushare 冒烟：--tushare-test 读取本地 token，验证 trade_cal 与 2000 积分接口。
            if (Array.IndexOf(args, "--tushare-test") >= 0)
            {
                var token = Services.GetRequiredService<IConfigStore>().Current.TushareToken;
                var (ok, message) = await TushareClient.TestTokenAsync(token).ConfigureAwait(false);
                AppLog.Write($"tushare test ok={ok} {message}");
            }

            // 报告清空冒烟：--reports-clear 调用报告中心的「全部删除」。
            if (Array.IndexOf(args, "--reports-clear") >= 0)
            {
                var reports = Services.GetRequiredService<ReportService>();
                var removed = await reports.DeleteAllAsync().ConfigureAwait(false);
                AppLog.Write($"reports cleared {removed}");
            }

            // 单条删除冒烟：--reports-delete <id> 删除一份报告（含导出的 Markdown）。
            var deleteReportArg = Array.IndexOf(args, "--reports-delete");
            if (deleteReportArg >= 0 && deleteReportArg + 1 < args.Length)
            {
                var reports = Services.GetRequiredService<ReportService>();
                await reports.DeleteAsync(args[deleteReportArg + 1]).ConfigureAwait(false);
                AppLog.Write($"report deleted {args[deleteReportArg + 1]}");
            }

            // 命令行直达页面：StockNext.exe --page reports
            // 自动化 / 定时复盘：--report 生成一份市场复盘后打开报告页。
            if (Array.IndexOf(args, "--report") >= 0)
            {
                var reports = Services.GetRequiredService<ReportService>();
                var snapshot = await data.GetMarketAsync().ConfigureAwait(false);
                var record = await reports.SaveMarketAsync(snapshot).ConfigureAwait(false);
                AppLog.Write($"market report generated {record.Title}");
            }

            // 自动化冒烟测试：--run-strategy 装入示例策略、运行选股并生成报告。
            if (Array.IndexOf(args, "--run-strategy") >= 0)
            {
                var strategy = Services.GetRequiredService<StrategyViewModel>();
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    await strategy.ActivateAsync();
                    await strategy.RunCommand.ExecuteAsync(null);
                });
                AppLog.Write("strategy smoke run done");
            }

            // 保存一次示例策略，验证脑图 -> JSON -> SQLite 的往返。
            if (Array.IndexOf(args, "--save-strategy") >= 0)
            {
                var strategy = Services.GetRequiredService<StrategyViewModel>();
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    await strategy.ActivateAsync();
                    await strategy.SaveCommand.ExecuteAsync(null);
                });
                AppLog.Write($"strategy saved id={strategy.StrategyId}");
            }

            // 低位横盘示例策略冒烟：--lowbase-strategy 装入示例策略、保存并运行（加 --no-run 只保存）。
            if (Array.IndexOf(args, "--lowbase-strategy") >= 0)
            {
                var strategy = Services.GetRequiredService<StrategyViewModel>();
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    await strategy.ActivateAsync();
                    strategy.NewLowBaseCommand.Execute(null);
                    await strategy.SaveCommand.ExecuteAsync(null);
                    if (Array.IndexOf(args, "--no-run") < 0)
                        await strategy.RunCommand.ExecuteAsync(null);
                });
                AppLog.Write($"lowbase strategy smoke done {strategy.StatusText}");
            }

            // 财报研读冒烟：--filing "D:\path\年度报告.pdf" 解析本地 PDF、入库并生成报告。
            var filingArg = Array.IndexOf(args, "--filing");
            if (filingArg >= 0 && filingArg + 1 < args.Length)
            {
                var filingVm = Services.GetRequiredService<FilingViewModel>();
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    await filingVm.ActivateAsync();
                    filingVm.LocalPath = args[filingArg + 1];
                    await filingVm.AnalyzeLocalCommand.ExecuteAsync(null);
                });
                AppLog.Write($"filing smoke done {filingVm.StatusText}");
            }

            // 巨潮网冒烟：--cninfo 600519 --cninfo-download（查询并下载首份年度报告解析）。
            var cninfoArg = Array.IndexOf(args, "--cninfo");
            if (cninfoArg >= 0 && cninfoArg + 1 < args.Length)
            {
                var filingVm = Services.GetRequiredService<FilingViewModel>();
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    await filingVm.ActivateAsync();
                    filingVm.CninfoCode = args[cninfoArg + 1];
                    await filingVm.QueryCninfoCommand.ExecuteAsync(null);
                    if (Array.IndexOf(args, "--cninfo-download") >= 0)
                    {
                        var target = filingVm.CninfoResults.FirstOrDefault(r => r.Announcement.CategoryName == "年度报告")
                                     ?? filingVm.CninfoResults.FirstOrDefault();
                        if (target is not null)
                            await filingVm.DownloadAnnouncementCommand.ExecuteAsync(target);
                    }
                });
                AppLog.Write($"cninfo smoke done {filingVm.StatusText}");
            }

            // 财报近 N 年环比冒烟：--filing-yoy 600519 [--years 5] 拉年度财务数据、计算环比并生成报告。
            var filingYoyArg = Array.IndexOf(args, "--filing-yoy");
            if (filingYoyArg >= 0 && filingYoyArg + 1 < args.Length)
            {
                var filingVm = Services.GetRequiredService<FilingViewModel>();
                var yearsArg = Array.IndexOf(args, "--years");
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    await filingVm.ActivateAsync();
                    filingVm.YoyCode = args[filingYoyArg + 1];
                    if (yearsArg >= 0 && yearsArg + 1 < args.Length)
                        filingVm.YoyYearsText = args[yearsArg + 1];
                    await filingVm.AnalyzeYoyCommand.ExecuteAsync(null);
                });
                AppLog.Write($"filing yoy smoke done {filingVm.YoyStatusText}");
            }

            // 海龟法则冒烟：--turtle 600519 [--capital 1000000] 拉日线、计算并入库。
            var turtleArg = Array.IndexOf(args, "--turtle");
            if (turtleArg >= 0 && turtleArg + 1 < args.Length)
            {
                var turtleVm = Services.GetRequiredService<TurtleViewModel>();
                var capitalArg = Array.IndexOf(args, "--capital");
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    await turtleVm.ActivateAsync();
                    turtleVm.Code = args[turtleArg + 1];
                    if (capitalArg >= 0 && capitalArg + 1 < args.Length)
                        turtleVm.CapitalText = args[capitalArg + 1];
                    await turtleVm.AnalyzeCommand.ExecuteAsync(null);
                });
                AppLog.Write($"turtle smoke done {turtleVm.StatusText}");
            }

            // 个股档案冒烟：--profile 600519 拉 F10 简况与日线、统计高低点 / 连涨连跌 / 横盘 / 低位横盘并入库。
            var profileArg = Array.IndexOf(args, "--profile");
            if (profileArg >= 0 && profileArg + 1 < args.Length)
            {
                var profileVm = Services.GetRequiredService<ProfileViewModel>();
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    await profileVm.ActivateAsync();
                    profileVm.Code = args[profileArg + 1];
                    await profileVm.AnalyzeCommand.ExecuteAsync(null);
                });
                AppLog.Write($"profile smoke done {profileVm.StatusText}");
            }

            // 资金流向冒烟：--fund-flow 拉取板块 / 个股资金流快照；加 --fund-analyze 再跑舆论与政策分析。
            if (Array.IndexOf(args, "--fund-flow") >= 0)
            {
                var flowSnapshot = await data.GetFundFlowAsync().ConfigureAwait(false);
                AppLog.Write($"fund flow smoke source={flowSnapshot.Source} sectors={flowSnapshot.Sectors.Count} stocks={flowSnapshot.Stocks.Count} net={flowSnapshot.Net} note={flowSnapshot.Note}");
                if (Array.IndexOf(args, "--fund-analyze") >= 0)
                {
                    var flowVm = Services.GetRequiredService<MoneyFlowViewModel>();
                    await Dispatcher.UIThread.InvokeAsync(async () =>
                    {
                        await flowVm.ActivateAsync();
                        await flowVm.AnalyzeCommand.ExecuteAsync(null);
                    });
                    AppLog.Write($"fund analysis smoke scope={flowVm.AnalysisScopeText} source={flowVm.AnalysisSourceText} sentiment={flowVm.SentimentText} citations={flowVm.Citations.Count} status={flowVm.AnalysisStatusText}");
                }
            }

            // 舆论资讯冒烟：--market-news 拉取过去一周资讯并记录条数。
            if (Array.IndexOf(args, "--market-news") >= 0)
            {
                var newsResult = await data.GetMarketNewsAsync(["银行", "半导体"]).ConfigureAwait(false);
                var policyCount = newsResult.Items.Count(i => i.Category == "policy");
                AppLog.Write($"market news smoke items={newsResult.Items.Count} policy={policyCount} window={newsResult.WindowStart}..{newsResult.WindowEnd} note={newsResult.Note}");
            }

            var index = Array.IndexOf(args, "--page");
            if (index >= 0 && index + 1 < args.Length)
            {
                var page = args[index + 1];
                await Dispatcher.UIThread.InvokeAsync(() => main.NavigateCommand.ExecuteAsync(page));
                AppLog.Write($"navigated to {page}");
            }

            AppLog.Write("dashboard activated");
        }
        catch (Exception ex)
        {
            AppLog.Write("bootstrap failed " + ex);
        }
    }
}
