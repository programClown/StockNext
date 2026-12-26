using System.Collections.ObjectModel;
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
    private readonly HashSet<string> _loadedPages = new(StringComparer.Ordinal);
    private CancellationTokenSource? _navCts;
    private int _navVersion;
    /// <summary>当前真正显示的页面。不能用 SidebarSelectedKey 判断：Sidebar.SelectedKey 双向绑定会在命令执行前先写入新值。</summary>
    private string _currentPageKey = "dashboard";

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
        SettingsViewModel settings,
        FilingViewModel filing,
        TurtleViewModel turtle,
        ProfileViewModel profile,
        MoneyFlowViewModel flow)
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
        Filing = filing;
        Turtle = turtle;
        Profile = profile;
        Flow = flow;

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
    public FilingViewModel Filing { get; }
    public TurtleViewModel Turtle { get; }
    public ProfileViewModel Profile { get; }
    public MoneyFlowViewModel Flow { get; }
    public ReportService Reports { get; }

    public static string VersionText =>
        $"StockNext v{Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.9.0"}";

    [ObservableProperty] private string _sidebarSelectedKey = "dashboard";
    [ObservableProperty] private bool _isDashboardPage = true;
    [ObservableProperty] private bool _isScreenerPage;
    [ObservableProperty] private bool _isStrategyPage;
    [ObservableProperty] private bool _isSectorPage;
    [ObservableProperty] private bool _isAiPage;
    [ObservableProperty] private bool _isReportsPage;
    [ObservableProperty] private bool _isFilingPage;
    [ObservableProperty] private bool _isTurtlePage;
    [ObservableProperty] private bool _isProfilePage;
    [ObservableProperty] private bool _isFlowPage;
    [ObservableProperty] private bool _isScriptsPage;
    [ObservableProperty] private bool _isSettingsPage;
    [ObservableProperty] private string _dataSourceCaption = "数据 · 未就绪";
    [ObservableProperty] private string _pythonCaption = "Python · 检测中";
    [ObservableProperty] private bool _isPageBusy;
    [ObservableProperty] private string _pageLoadingText = "正在加载…";
    [ObservableProperty] private bool _isDarkTheme = StockPalette.IsDark;
    [ObservableProperty] private bool _isHelpOpen;
    [ObservableProperty] private string _helpTitle = string.Empty;
    [ObservableProperty] private string _helpSummary = string.Empty;

    public ObservableCollection<HelpSection> HelpSections { get; } = [];

    /// <summary>侧栏每行的使用说明按钮：按页面 Key 弹出对应说明。</summary>
    [RelayCommand]
    private void ShowPageHelp(string? key)
    {
        var help = PageHelpCatalog.Get(string.IsNullOrWhiteSpace(key) ? _currentPageKey : key);
        HelpTitle = $"{help.PageName} · 使用说明";
        HelpSummary = help.Summary;
        HelpSections.Clear();
        foreach (var section in help.Sections)
            HelpSections.Add(section);
        IsHelpOpen = true;
    }

    [RelayCommand]
    private void ClosePageHelp() => IsHelpOpen = false;

    /// <summary>标题栏右侧的主题按钮：透明无边框，深色显示太阳、浅色显示月亮。</summary>
    [RelayCommand]
    private void ToggleTheme()
    {
        var dark = !StockPalette.IsDark;
        ApplyThemeFromSwitcher(dark);
        ToastService.Info(dark ? "已切换为深色主题" : "已切换为浅色主题");
    }

    [RelayCommand]
    private async Task NavigateAsync(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return;

        // 加载期间锁定导航：遮罩显示时不允许再切换页面。
        if (IsPageBusy)
            return;

        // 已加载过的页面直接切换，不再查数据；重复点击当前页也忽略。
        var alreadyLoaded = _loadedPages.Contains(key) || (key == "dashboard" && Dashboard.HasData);
        if (key == _currentPageKey)
        {
            // 侧栏双向绑定可能已把 SelectedKey 改成同一个值；这里只保证选中态同步。
            if (SidebarSelectedKey != key)
                SidebarSelectedKey = key;
            return;
        }

        _navCts?.Cancel();
        var cts = new CancellationTokenSource();
        _navCts = cts;
        var version = ++_navVersion;
        if (_currentPageKey == "flow" && key != "flow")
            Flow.Deactivate();
        _currentPageKey = key;

        // 先切页面与选中态，让侧栏立即响应。
        SidebarSelectedKey = key;
        IsDashboardPage = key == "dashboard";
        IsScreenerPage = key == "screener";
        IsStrategyPage = key == "strategy";
        IsSectorPage = key == "sector";
        IsAiPage = key == "ai";
        IsReportsPage = key == "reports";
        IsFilingPage = key == "filing";
        IsTurtlePage = key == "turtle";
        IsProfilePage = key == "profile";
        IsFlowPage = key == "flow";
        IsScriptsPage = key == "scripts";
        IsSettingsPage = key == "settings";

        if (alreadyLoaded)
        {
            IsPageBusy = false;
            RefreshStatus();
            // 回到这些页面时重新拉实时数据，不复用旧结果。
            if (key == "dashboard")
                _ = Dashboard.RefreshCommand.ExecuteAsync(null);
            else if (key == "sector")
                _ = Sector.RefreshCommand.ExecuteAsync(null);
            else if (key == "flow")
                _ = Flow.ActivateAsync();
            return;
        }

        IsPageBusy = true;
        PageLoadingText = LoadingTextFor(key);

        try
        {
            // 让遮罩先渲染一帧，再开始实际的数据加载。
            await Task.Delay(30, cts.Token).ConfigureAwait(true);
            await ActivatePageAsync(key, cts.Token).ConfigureAwait(true);
            if (version == _navVersion)
            {
                _loadedPages.Add(key);
                IsPageBusy = false;
            }
        }
        catch (OperationCanceledException)
        {
            if (version == _navVersion)
                IsPageBusy = false;
        }
        catch (Exception ex)
        {
            Services.AppLog.Write($"page {key} load failed {ex}");
            if (version == _navVersion)
            {
                IsPageBusy = false;
                PageLoadingText = $"加载失败：{ex.Message}";
            }
        }
        finally
        {
            if (version == _navVersion)
                RefreshStatus();
        }
    }

    private Task ActivatePageAsync(string key, CancellationToken ct) => key switch
    {
        "dashboard" => Dashboard.ActivateAsync(ct),
        "screener" => Screener.ActivateAsync(ct),
        "strategy" => Strategy.ActivateAsync(ct),
        "sector" => Sector.ActivateAsync(ct),
        "ai" => Ai.ActivateAsync(ct),
        "reports" => ReportsPage.ActivateAsync(ct),
        "filing" => Filing.ActivateAsync(ct),
        "turtle" => Turtle.ActivateAsync(ct),
        "profile" => Profile.ActivateAsync(ct),
        "flow" => Flow.ActivateAsync(ct),
        "scripts" => Scripts.ActivateAsync(ct),
        "settings" => Settings.ActivateAsync(ct),
        _ => Task.CompletedTask
    };

    private static string LoadingTextFor(string key) => key switch
    {
        "dashboard" => "正在载入市场行情…",
        "screener" => "正在准备选股条件…",
        "strategy" => "正在载入策略脑图…",
        "sector" => "正在载入产业链…",
        "ai" => "正在载入 AI 投研历史…",
        "reports" => "正在载入报告…",
        "filing" => "正在载入财报研读记录…",
        "turtle" => "正在载入海龟分析记录…",
        "profile" => "正在载入个股档案记录…",
        "flow" => "正在载入资金流向…",
        "scripts" => "正在检查 Python 环境…",
        "settings" => "正在载入设置…",
        _ => "正在加载…"
    };

    /// <summary>启动阶段已加载完成的页面（例如首页）标记为已加载，避免首次点击出现遮罩。</summary>
    public void MarkPageLoaded(string key) => _loadedPages.Add(key);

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

        DataSourceCaption = status.IsReady ? "数据 · 实时" : "数据 · 未就绪";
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
