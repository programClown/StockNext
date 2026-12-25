using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StockNext.Data.Services;
using StockNext.Storage;
using StockNext.Storage.Models;
using StockNext.Theming;
using TKCode.Arc;

namespace StockNext.ViewModels.Pages;

/// <summary>设置页：外观（主题 / 强调色 / 密度）、数据源、Python 解释器与目录。</summary>
public partial class SettingsViewModel : ObservableObject
{
    private readonly IConfigStore _store;
    private readonly IStockDataService _data;
    private bool _loading;

    public SettingsViewModel(IConfigStore store, IStockDataService data)
    {
        _store = store;
        _data = data;
        Load(_store.Current);
    }

    [ObservableProperty] private string _theme = "dark";
    [ObservableProperty] private string _accent = "green";
    [ObservableProperty] private bool _compact = true;
    [ObservableProperty] private bool _autoSetupPython;
    [ObservableProperty] private string _dataMode = "auto";
    [ObservableProperty] private string _refreshSeconds = "30";
    [ObservableProperty] private string _universe = "all";
    [ObservableProperty] private string _aiBaseUrl = "https://api.deepseek.com/v1";
    [ObservableProperty] private string _aiApiKey = string.Empty;
    [ObservableProperty] private string _aiModel = "deepseek-chat";
    [ObservableProperty] private string _tushareToken = string.Empty;
    [ObservableProperty] private string _tushareStatusText = "配置后行情脚本优先走 Tushare（比 akshare 稳定）；token 同时写入数据目录 tushare.json。";
    [ObservableProperty] private string _tushareBadgeText = "未配置";
    [ObservableProperty] private BadgeTone _tushareBadgeTone = BadgeTone.Neutral;
    [ObservableProperty] private bool _isTestingTushare;
    [ObservableProperty] private string _dataRootText = StoragePaths.Root;
    [ObservableProperty] private string _dataSummaryText = "正在统计数据目录…";
    [ObservableProperty] private string _statusText = "设置保存在数据目录的 config.json（本地化）。";
    [ObservableProperty] private string _environmentText = "—";
    [ObservableProperty] private bool _isBusy;

    public Task ActivateAsync(CancellationToken ct = default)
    {
        // 设置页不重新探测 Python，避免切换时卡顿；状态取最近一次检测结果。
        Load(_store.Current);
        EnvironmentText = _data.Python.Status.Message;
        RefreshDataSummary();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        try
        {
            IsBusy = true;
            var config = _store.Current;
            config.Theme = Theme;
            config.Accent = Accent;
            config.Compact = Compact;
            config.AutoSetupPython = AutoSetupPython;
            config.DataMode = DataMode;
            config.TushareToken = TushareToken.Trim();
            config.RefreshSeconds = int.TryParse(RefreshSeconds, NumberStyles.Integer, CultureInfo.InvariantCulture,
                out var seconds) ? Math.Clamp(seconds, 0, 3600) : 30;
            config.Universe = Universe;
            config.AiBaseUrl = AiBaseUrl.Trim();
            config.AiApiKey = AiApiKey.Trim();
            config.AiModel = AiModel.Trim();

            await _store.SaveAsync(config).ConfigureAwait(true);
            StockPalette.Apply(config.Theme, config.Accent, config.Compact);
            var status = await _data.Python.DetectAsync().ConfigureAwait(true);
            EnvironmentText = status.Message;
            RefreshDataSummary();
            UpdateTushareBadge();
            StatusText = string.IsNullOrWhiteSpace(config.TushareToken)
                ? "设置已保存并生效（未配置 Tushare Token，行情走 akshare / tkshare）。"
                : "设置已保存并生效：Tushare Token 已写入 config.json 与 tushare.json，行情 / 选股 / 海龟日线将优先走 Tushare。";
        }
        catch (Exception ex)
        {
            StatusText = $"保存失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task TestTushareAsync()
    {
        if (IsTestingTushare)
            return;
        try
        {
            IsTestingTushare = true;
            TushareStatusText = "正在连接 api.tushare.pro…";
            var (ok, message) = await TushareClient.TestTokenAsync(TushareToken).ConfigureAwait(true);
            TushareStatusText = message;
            TushareBadgeText = ok ? "已连接" : "连接失败";
            TushareBadgeTone = ok ? BadgeTone.Success : BadgeTone.Danger;
            StatusText = ok ? "Tushare 测试通过；保存设置后脚本即可使用。" : $"Tushare 测试未通过：{message}";
        }
        finally
        {
            IsTestingTushare = false;
        }
    }

    [RelayCommand]
    private void OpenDataFolder() => OpenFolder(StoragePaths.Root);

    [RelayCommand]
    private void OpenScriptsFolder() => OpenFolder(StoragePaths.Scripts);

    [RelayCommand]
    private void OpenReportsFolder() => OpenFolder(StoragePaths.Reports);

    [RelayCommand]
    private void OpenLogsFolder() => OpenFolder(StoragePaths.Logs);

    [RelayCommand]
    private void RefreshDataInfo() => RefreshDataSummary();

    /// <summary>清空数据目录 cache 下的可再生文件（行情快照、Tushare CSV 缓存等）。</summary>
    [RelayCommand]
    private async Task ClearCacheAsync()
    {
        try
        {
            StoragePaths.Ensure();
            var removed = 0;
            foreach (var path in Directory.EnumerateFiles(StoragePaths.Cache, "*", SearchOption.AllDirectories))
            {
                try
                {
                    File.Delete(path);
                    removed++;
                }
                catch (Exception)
                {
                    // 单个文件被占用时跳过。
                }
            }

            RefreshDataSummary();
            StatusText = $"已清理缓存文件 {removed} 个（行情快照与 Tushare 本地缓存会在下次刷新时重新生成）。";
            await Task.CompletedTask.ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusText = $"清理缓存失败：{ex.Message}";
        }
    }

    partial void OnTushareTokenChanged(string value)
    {
        if (!_loading)
            UpdateTushareBadge();
    }

    private void UpdateTushareBadge()
    {
        var hasToken = !string.IsNullOrWhiteSpace(TushareToken);
        TushareBadgeText = hasToken ? "已配置" : "未配置";
        TushareBadgeTone = hasToken ? BadgeTone.Info : BadgeTone.Neutral;
    }

    private void RefreshDataSummary()
    {
        try
        {
            StoragePaths.Ensure();
            var dbSize = File.Exists(StoragePaths.Database) ? new FileInfo(StoragePaths.Database).Length : 0;
            var reportCount = Directory.Exists(StoragePaths.Reports)
                ? Directory.EnumerateFiles(StoragePaths.Reports, "*.md").Count()
                : 0;
            var filingCount = Directory.Exists(StoragePaths.Filings)
                ? Directory.EnumerateFiles(StoragePaths.Filings).Count()
                : 0;
            DataSummaryText = $"数据库 {FormatBytes(dbSize)} · 报告 {reportCount} 份 · 财报原件 {filingCount} 份 · 缓存 {FormatBytes(DirSize(StoragePaths.Cache))} · 日志 {FormatBytes(DirSize(StoragePaths.Logs))}";
        }
        catch (Exception)
        {
            DataSummaryText = "统计数据目录失败";
        }
    }

    private static long DirSize(string path)
    {
        try
        {
            if (!Directory.Exists(path))
                return 0;
            long total = 0;
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch (Exception)
                {
                    // 忽略正在写入 / 已删除的文件。
                }
            }

            return total;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private static string FormatBytes(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / 1024d / 1024 / 1024:0.0} GB",
        >= 1024L * 1024 => $"{bytes / 1024d / 1024:0.0} MB",
        >= 1024 => $"{bytes / 1024d:0.0} KB",
        _ => $"{bytes} B"
    };

    private void Load(AppConfig config)
    {
        _loading = true;
        try
        {
            Theme = string.IsNullOrWhiteSpace(config.Theme) ? "dark" : config.Theme;
            Accent = string.IsNullOrWhiteSpace(config.Accent) ? "green" : config.Accent;
            Compact = config.Compact;
            AutoSetupPython = config.AutoSetupPython;
            DataMode = string.IsNullOrWhiteSpace(config.DataMode) ? "auto" : config.DataMode;
            RefreshSeconds = config.RefreshSeconds.ToString(CultureInfo.InvariantCulture);
            Universe = string.IsNullOrWhiteSpace(config.Universe) ? "all" : config.Universe;
            AiBaseUrl = string.IsNullOrWhiteSpace(config.AiBaseUrl) ? "https://api.deepseek.com/v1" : config.AiBaseUrl;
            AiApiKey = config.AiApiKey;
            AiModel = string.IsNullOrWhiteSpace(config.AiModel) ? "deepseek-chat" : config.AiModel;
            TushareToken = config.TushareToken ?? string.Empty;
            DataRootText = StoragePaths.Root;
            UpdateTushareBadge();
        }
        finally
        {
            _loading = false;
        }
    }

    partial void OnThemeChanged(string value) => PreviewTheme();

    partial void OnAccentChanged(string value) => PreviewTheme();

    partial void OnCompactChanged(bool value) => PreviewTheme();

    /// <summary>设置页改动立即预览，不必先点保存；落盘仍由「保存设置」完成。</summary>
    private void PreviewTheme()
    {
        if (_loading)
            return;
        StockPalette.Apply(string.IsNullOrWhiteSpace(Theme) ? "dark" : Theme,
            string.IsNullOrWhiteSpace(Accent) ? "green" : Accent, Compact);
    }

    private void OpenFolder(string path)
    {
        try
        {
            StoragePaths.Ensure();
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText = $"打开目录失败：{ex.Message}";
        }
    }
}
