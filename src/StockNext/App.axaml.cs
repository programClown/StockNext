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
                AppLog.Write($"ai plan generated prompt={prompt} apply={apply}");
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
