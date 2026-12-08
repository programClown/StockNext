using System.IO;
using System.Reflection;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StockNext.Data.Services;
using StockNext.Services;
using StockNext.Storage;
using StockNext.Storage.Models;
using StockNext.Theming;
using StockNext.ViewModels.Pages;

namespace StockNext.ViewModels;

/// <summary>窗口外壳：导航、主题、状态栏，以及各页面 ViewModel 的持有者。</summary>
public partial class MainViewModel : ObservableObject
{
    private readonly IStockDataService _data;
    private readonly IConfigStore _config;
    private readonly DispatcherTimer _statusTimer;
    private bool _navigatedOnce;

    public MainViewModel(
        IStockDataService data,
        IConfigStore config,
        ReportService reports,
        DashboardViewModel dashboard,
        ScreenerViewModel screener,
        StrategyViewModel strategy,
        SectorViewModel sector,
        AiViewModel ai,
        ReportsViewModel reportsPage,
        ScriptsViewModel scripts,
        SettingsViewModel settings)
    {
        _data = data;
        _config = config;
        Reports = reports;
        Dashboard = dashboard;
        Screener = screener;
        Strategy = strategy;
        Sector = sector;
        Ai = ai;
        ReportsPage = reportsPage;
        Scripts = scripts;
        Settings = settings;

        Ai.PlanRequested += async (_, plan) =>
        {
            try
            {
                await Strategy.ApplyPlanAsync(plan);
                await NavigateAsync("strategy");
            }
            catch (Exception ex)
            {
                Services.AppLog.Write("apply ai plan failed " + ex);
                Strategy.StatusText = $"载入 AI 策略失败：{ex.Message}";
            }
        };

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _statusTimer.Tick += (_, _) => RefreshStatus();
        _statusTimer.Start();
        RefreshStatus();
    }

    public DashboardViewModel Dashboard { get; }
    public ScreenerViewModel Screener { get; }
    public StrategyViewModel Strategy { get; }
    public SectorViewModel Sector { get; }
    public AiViewModel Ai { get; }
    public ReportsViewModel ReportsPage { get; }
    public ScriptsViewModel Scripts { get; }
    public SettingsViewModel Settings { get; }
    public ReportService Reports { get; }

    public static string VersionText =>
        $"StockNext v{Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.1.0"}";

    [ObservableProperty] private string _sidebarSelectedKey = "dashboard";
    [ObservableProperty] private bool _isDashboardPage = true;
    [ObservableProperty] private bool _isScreenerPage;
    [ObservableProperty] private bool _isStrategyPage;
    [ObservableProperty] private bool _isSectorPage;
    [ObservableProperty] private bool _isAiPage;
    [ObservableProperty] private bool _isReportsPage;
    [ObservableProperty] private bool _isScriptsPage;
    [ObservableProperty] private bool _isSettingsPage;
    [ObservableProperty] private string _dataSourceCaption = "数据 · 演示";
    [ObservableProperty] private string _pythonCaption = "Python · 检测中";
    [ObservableProperty] private bool _isDarkTheme = StockPalette.IsDark;

    /// <summary>标题栏右侧的主题按钮：透明无边框，深色显示太阳、浅色显示月亮。</summary>
    [RelayCommand]
    private void ToggleTheme() => ApplyThemeFromSwitcher(!StockPalette.IsDark);

    [RelayCommand]
    private async Task NavigateAsync(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return;

        SidebarSelectedKey = key;
        IsDashboardPage = key == "dashboard";
        IsScreenerPage = key == "screener";
        IsStrategyPage = key == "strategy";
        IsSectorPage = key == "sector";
        IsAiPage = key == "ai";
        IsReportsPage = key == "reports";
        IsScriptsPage = key == "scripts";
        IsSettingsPage = key == "settings";

        try
        {
            switch (key)
            {
                case "dashboard" when !_navigatedOnce || !Dashboard.HasData:
                    await Dashboard.ActivateAsync();
                    break;
                case "screener":
                    await Screener.ActivateAsync();
                    break;
                case "strategy":
                    await Strategy.ActivateAsync();
                    break;
                case "sector":
                    await Sector.ActivateAsync();
                    break;
                case "ai":
                    await Ai.ActivateAsync();
                    break;
                case "reports":
                    await ReportsPage.ActivateAsync();
                    break;
                case "scripts":
                    await Scripts.ActivateAsync();
                    break;
                case "settings":
                    await Settings.ActivateAsync();
                    break;
            }

            _navigatedOnce = true;
        }
        finally
        {
            RefreshStatus();
        }
    }

    /// <summary>标题栏主题按钮的切换：重写整套令牌并写回 config.json。</summary>
    public void ApplyThemeFromSwitcher(bool dark)
    {
        _config.Current.Theme = dark ? "dark" : "light";
        StockPalette.Apply(_config.Current.Theme, _config.Current.Accent, _config.Current.Compact);
        IsDarkTheme = dark;
        _ = SaveThemeAsync(_config.Current);
    }

    public void RefreshStatus()
    {
        IsDarkTheme = StockPalette.IsDark;
        var status = _data.Python.Status;
        PythonCaption = status.UsingBundledPython
            ? status.IsReady ? "Python · 内置就绪" : "Python · 内置缺依赖"
            : status.IsReady ? "Python · 实时数据就绪"
            : status.VenvReady ? "Python · 待装依赖"
            : status.PythonFound ? "Python · 未初始化"
            : "Python · 未检测";

        DataSourceCaption = _config.Current.DataMode == "demo"
            ? "数据 · 演示"
            : status.IsReady ? "数据 · 实时" : "数据 · 演示回退";
    }

    private async Task SaveThemeAsync(AppConfig config)
    {
        try
        {
            await _config.SaveAsync(config).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // 写盘失败不影响当前会话的主题。
        }
    }
}
