using System.Diagnostics;
using System.Text;
using StockNext.Data.Models;
using StockNext.Storage;

namespace StockNext.Data.Services;

public sealed class PythonRunResult
{
    public int ExitCode { get; init; }
    public bool TimedOut { get; init; }
    public string Stdout { get; init; } = string.Empty;
    public string Stderr { get; init; } = string.Empty;
    public bool Succeeded => ExitCode == 0 && !TimedOut;
    public string Error => TimedOut ? "执行超时" : ExitCode != 0 ? stderrFirst : string.Empty;

    private string stderrFirst
    {
        get
        {
            var text = string.IsNullOrWhiteSpace(Stderr) ? Stdout : Stderr;
            var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            return lines.Length == 0 ? "脚本执行失败" : lines[^1].Trim();
        }
    }
}

public sealed class ScriptDescriptor
{
    public string FileName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public bool IsBuiltin { get; init; }
    public string Path { get; init; } = string.Empty;
}

public interface IPythonBridge
{
    PythonEnvironmentStatus Status { get; }
    string ScriptsDirectory { get; }
    Task<PythonEnvironmentStatus> DetectAsync(CancellationToken ct = default);
    Task<PythonEnvironmentStatus> SetupAsync(IProgress<string>? progress = null, bool upgrade = false,
        CancellationToken ct = default);
    Task<List<PythonDependencyStatus>> CheckDependenciesAsync(CancellationToken ct = default);
    Task<PythonRunResult> RunScriptAsync(string scriptFileName, string? stdinJson, TimeSpan timeout,
        IProgress<string>? log = null, CancellationToken ct = default);
    IReadOnlyList<ScriptDescriptor> ListScripts();
    Task EnsureScriptsAsync(CancellationToken ct = default);
}

/// <summary>
/// Python 进程桥：探测解释器、创建虚拟环境、安装 tkshare，并把脚本作为独立进程运行。
/// 所有往来都是 UTF-8 JSON，C# 侧只认脚本 stdout 最后一行的 JSON 信封。
/// </summary>
public sealed class PythonBridge : IPythonBridge
{
    private const string Requirements = "requirements.txt";
    private readonly IConfigStore _config;
    private string _systemPython = string.Empty;
    private PythonEnvironmentStatus _status = new() { Message = "尚未检测 Python" };

    public PythonBridge(IConfigStore config)
    {
        _config = config;
        ScriptsDirectory = Storage.StoragePaths.Scripts;
    }

    public PythonEnvironmentStatus Status => _status;

    public string ScriptsDirectory { get; }

    private string VenvPython => Path.Combine(
        Storage.StoragePaths.PythonHome, "Scripts", OperatingSystem.IsWindows() ? "python.exe" : "bin/python");

    /// <summary>随发布目录打包的 CPython（python.org embeddable 发行版）。</summary>
    public static string BundledPythonPath => Path.Combine(AppContext.BaseDirectory, "python",
        OperatingSystem.IsWindows() ? "python.exe" : "bin/python3");

    public static bool HasBundledRuntime => File.Exists(BundledPythonPath);

    /// <summary>实际运行脚本的解释器：内置运行时 &gt; 虚拟环境 &gt; 系统 Python。</summary>
    private string ScriptPython => HasBundledRuntime
        ? BundledPythonPath
        : File.Exists(VenvPython) ? VenvPython : _systemPython;

    public async Task<PythonEnvironmentStatus> DetectAsync(CancellationToken ct = default)
    {
        Storage.StoragePaths.Ensure();
        var status = new PythonEnvironmentStatus
        {
            VenvPath = Storage.StoragePaths.PythonHome
        };

        if (HasBundledRuntime)
        {
            _systemPython = BundledPythonPath;
            status.UsingBundledPython = true;
            status.PythonFound = true;
            status.PythonPath = BundledPythonPath;
            // 内置运行时自带依赖，不需要再建 venv。
            status.VenvReady = true;
        }
        else
        {
            _systemPython = await FindSystemPythonAsync(ct).ConfigureAwait(false);
            status.PythonFound = !string.IsNullOrEmpty(_systemPython);
            status.PythonPath = _systemPython;
            status.VenvReady = File.Exists(VenvPython);
        }

        if (status.PythonFound)
        {
            var version = await ProbeAsync(ScriptPython, ["--version"], ct).ConfigureAwait(false);
            status.PythonVersion = (version.Stdout + version.Stderr).Trim();
        }

        if (status.VenvReady)
        {
            var import = await ProbeAsync(ScriptPython,
                ["-I", "-c", "import importlib.util as u; print('ok' if u.find_spec('tkshare') or u.find_spec('akshare') else 'missing')"],
                ct, TimeSpan.FromSeconds(45)).ConfigureAwait(false);
            status.DependenciesReady = import.Succeeded && import.Stdout.Contains("ok", StringComparison.Ordinal);
        }

        status.Message = !status.PythonFound
            ? "未找到 Python，已切换到演示数据；安装 Python 3.10+ 后可接入实时行情。"
            : status.UsingBundledPython
                ? status.DependenciesReady
                    ? "内置 Python 运行时就绪，不依赖目标机安装 Python。"
                    : "内置 Python 已打包，但缺少 akshare / pandas；请重新打包或安装依赖。"
                : !status.VenvReady
                    ? "已找到 Python，尚未创建虚拟环境。"
                    : !status.DependenciesReady
                        ? "虚拟环境已就绪，尚未安装 akshare / pandas。"
                        : "Python 环境就绪，可运行 tkshare / akshare 脚本与实时选股。";

        _status = status;
        return status;
    }

    public async Task<PythonEnvironmentStatus> SetupAsync(IProgress<string>? progress = null,
        bool upgrade = false, CancellationToken ct = default)
    {
        Storage.StoragePaths.Ensure();
        if (string.IsNullOrEmpty(_systemPython))
            await DetectAsync(ct).ConfigureAwait(false);

        if (string.IsNullOrEmpty(_systemPython))
            throw new InvalidOperationException("未找到 Python。请安装 Python 3.10+，或使用自带内置 Python 的发布版。");

        var requirements = Path.Combine(ScriptsDirectory, Requirements);
        var pipArgs = new List<string> { "-m", "pip", "install", "--disable-pip-version-check" };
        if (upgrade)
            pipArgs.Add("--upgrade");
        pipArgs.Add("-r");
        pipArgs.Add(requirements);

        if (HasBundledRuntime)
        {
            progress?.Report("> 使用随程序打包的内置 Python，无需创建虚拟环境");
            if (_status.DependenciesReady && !upgrade)
                return _status;

            progress?.Report(upgrade ? "> 更新内置 Python 的全部依赖…" : "> 向内置 Python 安装缺失依赖…");
            var install = await ProbeAsync(BundledPythonPath, [.. pipArgs],
                ct, TimeSpan.FromMinutes(20), progress).ConfigureAwait(false);
            if (!install.Succeeded)
                throw new InvalidOperationException(
                    "内置 Python 缺少依赖且无法安装；请重新运行 build/pack.ps1 并确认打包时已包含 site-packages。");

            return await DetectAsync(ct).ConfigureAwait(false);
        }

        if (!File.Exists(VenvPython))
        {
            progress?.Report($"> 创建虚拟环境 {Storage.StoragePaths.PythonHome}");
            var venv = await ProbeAsync(_systemPython,
                ["-m", "venv", Storage.StoragePaths.PythonHome], ct, TimeSpan.FromMinutes(3),
                progress).ConfigureAwait(false);
            if (!venv.Succeeded)
                throw new InvalidOperationException($"创建虚拟环境失败：{venv.Error}");
        }
        else
        {
            progress?.Report("> 虚拟环境已存在，跳过创建");
        }

        progress?.Report(upgrade
            ? "> 更新依赖（akshare / pandas），可能需要几分钟…"
            : "> 安装依赖（akshare / pandas），首次可能需要几分钟…");
        var pip = await ProbeAsync(VenvPython, [.. pipArgs],
            ct, TimeSpan.FromMinutes(20), progress).ConfigureAwait(false);
        if (!pip.Succeeded)
            throw new InvalidOperationException($"安装依赖失败：{pip.Error}");

        // tkshare 在部分 PyPI 镜像上不存在；装不上就沿用 akshare，接口同名。
        progress?.Report("> 尝试安装 tkshare（可选，镜像缺失时忽略）");
        var tk = await ProbeAsync(VenvPython,
            ["-m", "pip", "install", "--disable-pip-version-check", "tkshare"],
            ct, TimeSpan.FromMinutes(5), progress).ConfigureAwait(false);
        progress?.Report(tk.Succeeded ? "> tkshare 已安装" : "> tkshare 不可用，将使用 akshare");

        progress?.Report("> 依赖安装完成");
        return await DetectAsync(ct).ConfigureAwait(false);
    }

    public async Task<List<PythonDependencyStatus>> CheckDependenciesAsync(CancellationToken ct = default)
    {
        var result = new List<PythonDependencyStatus>();
        var requirements = Path.Combine(ScriptsDirectory, Requirements);
        if (!File.Exists(requirements))
            return result;

        var specs = ParseRequirements(await File.ReadAllLinesAsync(requirements, ct).ConfigureAwait(false));
        if (specs.Count == 0)
            return result;

        var exe = ScriptPython;
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
        {
            foreach (var spec in specs)
            {
                result.Add(new PythonDependencyStatus
                {
                    Name = spec.Name,
                    Requirement = spec.Spec,
                    State = "unknown",
                    Message = "Python 尚未就绪"
                });
            }

            return result;
        }

        var installed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var probe = await ProbeAsync(exe,
            ["-c", "import json,importlib.metadata as m; print(json.dumps({(d.metadata.get('Name') or '').lower(): d.version for d in m.distributions()}))"],
            ct, TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        if (probe.Succeeded)
        {
            var json = probe.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim();
            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    var map = System.Text.Json.JsonSerializer.Deserialize(json,
                        Serialization.StockJsonContext.Default.DictionaryStringString);
                    if (map is not null)
                    {
                        foreach (var pair in map)
                            installed[NormalizePackage(pair.Key)] = pair.Value;
                    }
                }
                catch (System.Text.Json.JsonException)
                {
                    // 版本探测失败时全部标为未知，界面仍可点安装。
                }
            }
        }

        foreach (var spec in specs)
        {
            var key = NormalizePackage(spec.Name);
            installed.TryGetValue(key, out var version);
            var state = "ok";
            var message = string.Empty;
            if (string.IsNullOrWhiteSpace(version))
            {
                state = "missing";
                message = "环境里没有这个包";
            }
            else if (spec.MinVersion is not null && IsOlder(version, spec.MinVersion))
            {
                state = "outdated";
                message = $"{version} 低于 {spec.Spec}";
            }

            result.Add(new PythonDependencyStatus
            {
                Name = spec.Name,
                Requirement = spec.Spec,
                InstalledVersion = version ?? string.Empty,
                State = state,
                Message = message
            });
        }

        return result;
    }

    private sealed record RequirementSpec(string Name, string Spec, string? MinVersion);

    private static List<RequirementSpec> ParseRequirements(IEnumerable<string> lines)
    {
        var result = new List<RequirementSpec>();
        foreach (var raw in lines)
        {
            var line = raw;
            var comment = line.IndexOf('#');
            if (comment >= 0)
                line = line[..comment];
            line = line.Trim();
            if (line.Length == 0 || line.StartsWith('-') || line.StartsWith("git+", StringComparison.OrdinalIgnoreCase))
                continue;

            var match = System.Text.RegularExpressions.Regex.Match(line,
                "^([A-Za-z0-9_.-]+)(?:\\[[^\\]]*\\])?\\s*(.*)$");
            if (!match.Success)
                continue;

            var name = match.Groups[1].Value;
            var spec = match.Groups[2].Value.Trim();
            var versionMatch = System.Text.RegularExpressions.Regex.Match(spec,
                "(?:>=|==|~=|>)\\s*([0-9][0-9A-Za-z_.+-]*)");
            var min = versionMatch.Success ? versionMatch.Groups[1].Value : null;
            result.Add(new RequirementSpec(name, spec, min));
        }

        return result;
    }

    private static string NormalizePackage(string name)
        => name.Trim().ToLowerInvariant().Replace('_', '-').Replace('.', '-');

    private static bool IsOlder(string installed, string required)
    {
        static string Clean(string value)
        {
            var end = 0;
            while (end < value.Length && (char.IsDigit(value[end]) || value[end] == '.'))
                end++;
            return value[..end].TrimEnd('.');
        }

        return Version.TryParse(Clean(installed), out var current)
               && Version.TryParse(Clean(required), out var minimum)
               && current < minimum;
    }

    public async Task EnsureScriptsAsync(CancellationToken ct = default)
    {
        Storage.StoragePaths.Ensure();
        var bundled = Storage.StoragePaths.BundledScripts;
        if (!Directory.Exists(bundled))
            return;

        foreach (var source in Directory.EnumerateFiles(bundled))
        {
            var name = Path.GetFileName(source);
            var target = Path.Combine(ScriptsDirectory, name);
            // 内置脚本始终跟随程序版本更新；用户自己的脚本（不重名）不会被碰。
            if (!File.Exists(target) || !await SameContentAsync(source, target, ct).ConfigureAwait(false))
                File.Copy(source, target, overwrite: true);
        }
    }

    private static async Task<bool> SameContentAsync(string left, string right, CancellationToken ct)
    {
        var a = await File.ReadAllBytesAsync(left, ct).ConfigureAwait(false);
        var b = await File.ReadAllBytesAsync(right, ct).ConfigureAwait(false);
        return a.AsSpan().SequenceEqual(b);
    }

    public IReadOnlyList<ScriptDescriptor> ListScripts()
    {
        var result = new List<ScriptDescriptor>();
        if (!Directory.Exists(ScriptsDirectory))
            return result;

        foreach (var path in Directory.EnumerateFiles(ScriptsDirectory, "*.py").OrderBy(p => p, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            if (name.StartsWith('_'))
                continue;

            var (title, description) = ReadScriptHeader(path);
            result.Add(new ScriptDescriptor
            {
                FileName = name,
                DisplayName = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(name) : title,
                Description = description,
                IsBuiltin = File.Exists(Path.Combine(Storage.StoragePaths.BundledScripts, name)),
                Path = path
            });
        }

        return result;
    }

    public async Task<PythonRunResult> RunScriptAsync(string scriptFileName, string? stdinJson, TimeSpan timeout,
        IProgress<string>? log = null, CancellationToken ct = default)
    {
        var path = Path.Combine(ScriptsDirectory, scriptFileName);
        if (!File.Exists(path))
            return new PythonRunResult { ExitCode = -1, Stderr = $"脚本不存在：{path}" };

        var exe = ScriptPython;
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            return new PythonRunResult { ExitCode = -1, Stderr = "Python 尚未就绪" };

        return await RunAsync(exe, ["-u", path], stdinJson, timeout, log, ct,
            _config.Current.TushareToken).ConfigureAwait(false);
    }

    private static async Task<PythonRunResult> RunAsync(string exe, IReadOnlyList<string> arguments,
        string? stdinJson, TimeSpan timeout, IProgress<string>? log, CancellationToken ct,
        string? tushareToken = null)
    {
        var output = new StringBuilder();
        var error = new StringBuilder();
        var startInfo = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);
        startInfo.Environment["PYTHONIOENCODING"] = "utf-8";
        startInfo.Environment["PYTHONUTF8"] = "1";
        startInfo.Environment["PYTHONUNBUFFERED"] = "1";
        // Python 侧把可复用的行情缓存写到 数据目录\cache，与 C# 侧共用同一份本地化数据目录。
        startInfo.Environment["STOCKNEXT_DATA_DIR"] = Storage.StoragePaths.Root;
        if (!string.IsNullOrWhiteSpace(tushareToken))
            startInfo.Environment["TUSHARE_TOKEN"] = tushareToken.Trim();

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            output.AppendLine(e.Data);
            log?.Report(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            error.AppendLine(e.Data);
            log?.Report(e.Data);
        };

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            return new PythonRunResult { ExitCode = -1, Stderr = ex.Message };
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            if (!string.IsNullOrEmpty(stdinJson))
                await process.StandardInput.WriteAsync(stdinJson.AsMemory(), ct).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(ct).ConfigureAwait(false);
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // 脚本没读 stdin 就退出时写管道会失败，结果以退出码为准。
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            timedOut = !ct.IsCancellationRequested;
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception)
            {
                // 进程已退出。
            }

            if (ct.IsCancellationRequested)
                throw;
        }

        return new PythonRunResult
        {
            ExitCode = timedOut ? -2 : process.ExitCode,
            TimedOut = timedOut,
            Stdout = output.ToString(),
            Stderr = error.ToString()
        };
    }

    private async Task<string> FindSystemPythonAsync(CancellationToken ct)
    {
        foreach (var candidate in new[] { "python", "python3", "py" })
        {
            if (candidate == "py")
            {
                var py = await ProbeCandidateAsync("py", ["-3"], ct).ConfigureAwait(false);
                if (py is not null)
                    return py;
                continue;
            }

            var found = await ProbeCandidateAsync(candidate, [], ct).ConfigureAwait(false);
            if (found is not null)
                return found;
        }

        return string.Empty;
    }

    private static async Task<string?> ProbeCandidateAsync(string exe, string[] prefix, CancellationToken ct)
    {
        var result = await ProbeAsync(exe, [.. prefix, "-c", "import sys; print(sys.executable)"], ct,
            TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        if (!result.Succeeded)
            return null;
        var path = result.Stdout.Trim().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault()?.Trim();
        return !string.IsNullOrEmpty(path) && File.Exists(path) ? path : null;
    }

    private static async Task<PythonRunResult> ProbeAsync(string exe, string[] arguments, CancellationToken ct,
        TimeSpan? timeout = null, IProgress<string>? progress = null)
    {
        try
        {
            return await RunAsync(exe, arguments, null, timeout ?? TimeSpan.FromSeconds(20), progress, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new PythonRunResult { ExitCode = -2, TimedOut = true, Stderr = "超时" };
        }
        catch (Exception ex)
        {
            return new PythonRunResult { ExitCode = -1, Stderr = ex.Message };
        }
    }

    private static (string Title, string Description) ReadScriptHeader(string path)
    {
        try
        {
            using var reader = new StreamReader(path, Encoding.UTF8);
            var title = string.Empty;
            var description = string.Empty;
            for (var i = 0; i < 8; i++)
            {
                var line = reader.ReadLine();
                if (line is null)
                    break;
                var trimmed = line.TrimStart('#', ' ', '﻿');
                if (trimmed.StartsWith("name:", StringComparison.OrdinalIgnoreCase))
                    title = trimmed[5..].Trim();
                else if (trimmed.StartsWith("desc:", StringComparison.OrdinalIgnoreCase))
                    description = trimmed[5..].Trim();
            }

            return (title, description);
        }
        catch (Exception)
        {
            return (string.Empty, string.Empty);
        }
    }
}
