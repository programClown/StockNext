using System;
using System.IO;

namespace StockNext.Storage;

/// <summary>
/// 应用数据目录：全部本地化，不默认写系统目录。
/// 1) exe 旁有 portable.txt → exe\data（兼容旧便携模式）；
/// 2) 从源码构建目录（src\StockNext\bin\...）运行时 → 仓库根目录\data；
/// 3) 发布版（dist\...\StockNext.exe）→ exe 同目录\data（data 文件夹跟着发布目录走，可整体拷贝迁移）；
/// 4) 发布目录不可写（例如装在 Program Files）→ 回退 %AppData%\StockNext。
/// </summary>
public static class StoragePaths
{
    public const string PortableMarker = "portable.txt";

    public static string Root { get; } = ResolveRoot();

    /// <summary>SQLite 数据库：策略、报告、运行记录、自选股、财报提取、海龟分析。</summary>
    public static string Database { get; } = Path.Combine(Root, "stocknext.db");

    /// <summary>应用配置（主题、数据源、AI 接口等）。</summary>
    public static string Config { get; } = Path.Combine(Root, "config.json");

    /// <summary>Tushare Token 的独立本地记录（与 config.json 同步读写，方便单独备份 / 查看）。</summary>
    public static string TushareConfig { get; } = Path.Combine(Root, "tushare.json");

    /// <summary>运行日志目录。</summary>
    public static string Logs { get; } = Path.Combine(Root, "logs");

    /// <summary>Python 虚拟环境（开发模式用；发布版自带 exe\python）。</summary>
    public static string PythonHome { get; } = Path.Combine(Root, "python");

    /// <summary>导出的报告。</summary>
    public static string Reports { get; } = Path.Combine(Root, "reports");

    /// <summary>下载 / 导入的财报 PDF 原件。</summary>
    public static string Filings { get; } = Path.Combine(Root, "filings");

    /// <summary>缓存目录（Python 行情 / Tushare 本地缓存等可再生的中间数据）。</summary>
    public static string Cache { get; } = Path.Combine(Root, "cache");

    public static bool IsPortable { get; } = Path.GetFullPath(Root)
        .StartsWith(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "data")), StringComparison.OrdinalIgnoreCase);

    public static void Ensure()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Reports);
        Directory.CreateDirectory(Filings);
        Directory.CreateDirectory(Cache);
        Directory.CreateDirectory(Logs);
        WriteDataGuide();
    }

    /// <summary>数据目录第一次创建时写一份说明文件，方便用户直接打开 data 目录看懂每个文件 / 文件夹。</summary>
    private static void WriteDataGuide()
    {
        try
        {
            var path = Path.Combine(Root, "README.txt");
            if (File.Exists(path))
                return;
            File.WriteAllText(path,
                """
                StockNext 本地数据目录（全部数据都保存在这里，可整体拷贝迁移）

                stocknext.db    SQLite 数据库：策略、报告、运行记录、财报提取、AI 想法
                config.json     应用设置：主题、强调色、数据源、AI 接口等
                tushare.json    Tushare Pro Token 记录（与 config.json 同步读写）
                reports\        导出的 Markdown 报告（报告中心里的每份报告都会同步写到这里）
                filings\        下载 / 导入的财报 PDF 原件
                cache\          Python 行情缓存（Tushare CSV 等），可随时清理，下次刷新自动重建
                logs\           运行日志 app.log
                python\         Python 虚拟环境（开发模式使用；发布版自带 exe\python）

                全部使用实时数据（Tushare / akshare / 腾讯实时行情），不使用演示数据。
                红涨绿跌：界面里的上涨用红色、下跌用绿色。
                """);
        }
        catch (Exception)
        {
            // 只读目录或写入失败不影响程序运行。
        }
    }

    /// <summary>内置脚本目录：随发布目录一起分发。</summary>
    public static string BundledScripts { get; } = Path.Combine(AppContext.BaseDirectory, "scripts");

    private static string ResolveRoot()
    {
        var exeDir = AppContext.BaseDirectory;
        try
        {
            // 旧便携约定：exe 旁放 portable.txt 时数据在 exe\data。
            if (!string.IsNullOrEmpty(exeDir) && File.Exists(Path.Combine(exeDir, PortableMarker)))
                return Path.Combine(exeDir, "data");
        }
        catch (Exception)
        {
            // 忽略，继续探测。
        }

        try
        {
            var normalized = exeDir.Replace('\\', '/');
            // 开发模式：src/StockNext/bin/<配置>/<tfm>/ → 上溯到仓库根目录，数据放 根目录\data。
            if (normalized.Contains("/src/StockNext/bin/", StringComparison.OrdinalIgnoreCase))
            {
                var dir = new DirectoryInfo(exeDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                for (var depth = 0; depth < 8 && dir is not null; depth++, dir = dir.Parent)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "StockNext.slnx")))
                        return Path.Combine(dir.FullName, "data");
                }
            }
        }
        catch (Exception)
        {
            // 取不到路径时走下面的发布版逻辑。
        }

        try
        {
            // 发布版：exe 同目录下的 data 文件夹，真正本地化、随目录迁移。
            if (!string.IsNullOrEmpty(exeDir))
            {
                var local = Path.Combine(exeDir, "data");
                Directory.CreateDirectory(local);
                var probe = Path.Combine(local, ".write-test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return local;
            }
        }
        catch (Exception)
        {
            // exe 目录只读（如 Program Files）时回退 AppData。
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StockNext");
    }
}
