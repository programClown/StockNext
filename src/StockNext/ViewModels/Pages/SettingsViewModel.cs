using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StockNext.Data.Services;
using StockNext.Storage;
using StockNext.Storage.Models;
using StockNext.Theming;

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
    [ObservableProperty] private string _statusText = "设置保存在 config.json，随账号目录一起迁移。";
    [ObservableProperty] private string _environmentText = "—";
    [ObservableProperty] private bool _isBusy;

    public Task ActivateAsync(CancellationToken ct = default)
    {
        // 设置页不重新探测 Python，避免切换时卡顿；状态取最近一次检测结果。
        Load(_store.Current);
        EnvironmentText = _data.Python.Status.Message;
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
            StatusText = "设置已保存并生效。";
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
    private void OpenDataFolder() => OpenFolder(StoragePaths.Root);

    [RelayCommand]
    private void OpenScriptsFolder() => OpenFolder(StoragePaths.Scripts);

    [RelayCommand]
    private void OpenReportsFolder() => OpenFolder(StoragePaths.Reports);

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
