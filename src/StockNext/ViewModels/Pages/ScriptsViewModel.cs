using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StockNext.Data.Models;
using StockNext.Data.Services;
using StockNext.Services;
using StockNext.Storage;

namespace StockNext.ViewModels.Pages;

/// <summary>脚本页：Python 环境检测 / 一键安装依赖 / 运行内置或自定义脚本，输出实时滚动。</summary>
public partial class ScriptsViewModel : ObservableObject
{
    private readonly IStockDataService _data;
    private readonly StringBuilder _log = new();
    private bool _activated;

    public ScriptsViewModel(IStockDataService data) => _data = data;

    public ObservableCollection<ScriptRow> Scripts { get; } = [];
    public ObservableCollection<DependencyRow> Dependencies { get; } = [];

    [ObservableProperty] private ScriptRow? _selectedScript;
    [ObservableProperty] private string _envMessage = "尚未检测 Python";
    [ObservableProperty] private string _pythonVersion = "—";
    [ObservableProperty] private string _pythonPath = "—";
    [ObservableProperty] private string _logText = string.Empty;
    [ObservableProperty] private string _statusText = "点击「检测环境」开始。";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _pythonFound;
    [ObservableProperty] private bool _venvReady;
    [ObservableProperty] private bool _dependenciesReady;
    [ObservableProperty] private bool _isReady;
    [ObservableProperty] private bool _usingBundledPython;
    [ObservableProperty] private bool _isCheckingDependencies;
    [ObservableProperty] private string _dependencySummary = "等待检测依赖…";
    [ObservableProperty] private bool _hasMissingDependencies;
    [ObservableProperty] private bool _hasOutdatedDependencies;

    public string EnvStateText => IsReady ? "就绪"
        : !PythonFound ? "未检测"
        : UsingBundledPython ? "内置缺依赖"
        : !VenvReady ? "待初始化"
        : "待装依赖";

    public TKCode.Arc.BadgeTone EnvTone => IsReady ? TKCode.Arc.BadgeTone.Success
        : PythonFound ? TKCode.Arc.BadgeTone.Warning
        : TKCode.Arc.BadgeTone.Danger;

    partial void OnIsReadyChanged(bool value) => RaiseEnvState();

    partial void OnPythonFoundChanged(bool value) => RaiseEnvState();

    partial void OnVenvReadyChanged(bool value) => RaiseEnvState();

    partial void OnUsingBundledPythonChanged(bool value) => RaiseEnvState();

    private void RaiseEnvState()
    {
        OnPropertyChanged(nameof(EnvStateText));
        OnPropertyChanged(nameof(EnvTone));
    }

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        if (_activated)
            return;
        _activated = true;
        RefreshScripts();
        // 环境在启动阶段已探测；这里只读取缓存状态并对照依赖，避免切换时再等一次 Python 探测。
        ApplyStatus(_data.Python.Status);
        StatusText = _data.Python.Status.Message;
        await LoadDependenciesAsync(ct).ConfigureAwait(true);
    }

    [RelayCommand]
    private Task DetectAsync() => DetectCoreAsync(CancellationToken.None);

    private async Task DetectCoreAsync(CancellationToken ct)
    {
        try
        {
            IsBusy = true;
            StatusText = "正在检测 Python…";
            var status = await _data.Python.DetectAsync(ct).ConfigureAwait(true);
            ApplyStatus(status);
            StatusText = status.Message;
            RefreshScripts();
            await LoadDependenciesAsync(ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            StatusText = $"检测失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SetupAsync()
    {
        try
        {
            IsBusy = true;
            _log.Clear();
            LogText = string.Empty;
            AppendLog("> 开始配置 Python 环境");
            var progress = new Progress<string>(AppendLog);
            var status = await _data.Python.SetupAsync(progress).ConfigureAwait(true);
            ApplyStatus(status);
            await LoadDependenciesAsync().ConfigureAwait(true);
            StatusText = "依赖安装完成。";
            AppendLog("> 完成");
            ToastService.Success("Python 环境配置完成");
        }
        catch (Exception ex)
        {
            StatusText = $"配置失败：{ex.Message}";
            AppendLog("!! " + ex.Message);
            ToastService.Error("Python 环境配置失败", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }


    [RelayCommand]
    private Task RefreshDependenciesAsync() => RefreshDependenciesCoreAsync(CancellationToken.None);

    private async Task RefreshDependenciesCoreAsync(CancellationToken ct)
    {
        try
        {
            IsCheckingDependencies = true;
            DependencySummary = "正在对照 requirements.txt…";
            var statuses = await _data.Python.CheckDependenciesAsync(ct).ConfigureAwait(true);
            Dependencies.Clear();
            foreach (var status in statuses)
                Dependencies.Add(new DependencyRow(status));

            var missing = statuses.Count(s => s.State == "missing");
            var outdated = statuses.Count(s => s.State == "outdated");
            var ok = statuses.Count(s => s.IsOk);
            HasMissingDependencies = missing > 0;
            HasOutdatedDependencies = outdated > 0;
            DependencySummary = statuses.Count == 0
                ? "没有找到 requirements.txt"
                : $"共 {statuses.Count} 个依赖：{ok} 个已安装、{outdated} 个可更新、{missing} 个缺失。";
        }
        catch (Exception ex)
        {
            DependencySummary = $"依赖检测失败：{ex.Message}";
        }
        finally
        {
            IsCheckingDependencies = false;
        }
    }

    private Task LoadDependenciesAsync(CancellationToken ct = default) => RefreshDependenciesCoreAsync(ct);

    [RelayCommand]
    private async Task InstallMissingAsync()
    {
        try
        {
            IsBusy = true;
            _log.Clear();
            LogText = string.Empty;
            AppendLog("> 安装缺失依赖");
            var progress = new Progress<string>(AppendLog);
            var status = await _data.Python.SetupAsync(progress, upgrade: false).ConfigureAwait(true);
            ApplyStatus(status);
            await LoadDependenciesAsync().ConfigureAwait(true);
            StatusText = "缺失依赖已处理。";
            ToastService.Success("缺失依赖已处理");
        }
        catch (Exception ex)
        {
            StatusText = $"安装失败：{ex.Message}";
            AppendLog("!! " + ex.Message);
            ToastService.Error("安装缺失依赖失败", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UpdateDependenciesAsync()
    {
        try
        {
            IsBusy = true;
            _log.Clear();
            LogText = string.Empty;
            AppendLog("> 更新 dependencies（pip --upgrade）");
            var progress = new Progress<string>(AppendLog);
            var status = await _data.Python.SetupAsync(progress, upgrade: true).ConfigureAwait(true);
            ApplyStatus(status);
            await LoadDependenciesAsync().ConfigureAwait(true);
            StatusText = "依赖已更新到 requirements.txt 要求的最新版本。";
            ToastService.Success("依赖已更新");
        }
        catch (Exception ex)
        {
            StatusText = $"更新失败：{ex.Message}";
            AppendLog("!! " + ex.Message);
            ToastService.Error("更新依赖失败", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RunScriptAsync(ScriptRow? script)
    {
        var target = script ?? SelectedScript;
        if (target is null || IsBusy)
            return;

        try
        {
            IsBusy = true;
            SelectedScript = target;
            _log.Clear();
            LogText = string.Empty;
            AppendLog($"> 运行 {target.FileName}");
            StatusText = "脚本运行中…";
            var progress = new Progress<string>(AppendLog);
            var result = await _data.RunUserScriptAsync(target.FileName, progress).ConfigureAwait(true);
            AppendLog(result.Succeeded ? "> 脚本结束（exit 0）" : $"!! 脚本失败：{result.Error}");
            StatusText = result.Succeeded ? "脚本运行完成。" : $"脚本失败：{result.Error}";
            if (result.Succeeded)
                ToastService.Success("脚本运行完成", target.FileName);
            else
                ToastService.Error("脚本运行失败", result.Error);
        }
        catch (Exception ex)
        {
            StatusText = $"运行失败：{ex.Message}";
            AppendLog("!! " + ex.Message);
            ToastService.Error("脚本运行失败", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void RefreshScripts()
    {
        var selected = SelectedScript?.FileName;
        Scripts.Clear();
        foreach (var descriptor in _data.Python.ListScripts())
            Scripts.Add(new ScriptRow(descriptor));
        SelectedScript = Scripts.FirstOrDefault(s => s.FileName == selected) ?? Scripts.FirstOrDefault();
    }

    [RelayCommand]
    private void OpenScriptsFolder() => OpenFolder(StoragePaths.BundledScripts);

    [RelayCommand]
    private void OpenDataFolder() => OpenFolder(StoragePaths.Root);

    private void ApplyStatus(PythonEnvironmentStatus status)
    {
        PythonFound = status.PythonFound;
        VenvReady = status.VenvReady;
        DependenciesReady = status.DependenciesReady;
        UsingBundledPython = status.UsingBundledPython;
        IsReady = status.IsReady;
        EnvMessage = status.Message;
        PythonVersion = string.IsNullOrWhiteSpace(status.PythonVersion) ? "—" : status.PythonVersion;
        PythonPath = string.IsNullOrWhiteSpace(status.PythonPath) ? "—" : status.PythonPath;
    }

    private void AppendLog(string line)
    {
        _log.AppendLine(line);
        LogText = _log.ToString();
    }

    private void OpenFolder(string path)
    {
        try
        {
            StoragePaths.Ensure();
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            ToastService.Info("已打开目录", path);
        }
        catch (Exception ex)
        {
            StatusText = $"打开目录失败：{ex.Message}";
            ToastService.Error("打开目录失败", ex.Message);
        }
    }
}
