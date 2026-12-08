using System;
using System.IO;

namespace StockNext.Storage;

/// <summary>
/// 应用数据目录。默认 %AppData%\StockNext；exe 旁放 portable.txt 时改为 exe\data，
/// 整个文件夹拷走即可迁移（与 LunaTV.AI 的约定一致）。
/// </summary>
public static class StoragePaths
{
    public const string PortableMarker = "portable.txt";

    public static string Root { get; } = ResolveRoot();

    /// <summary>SQLite 数据库：策略、报告、运行记录、自选股。</summary>
    public static string Database { get; } = Path.Combine(Root, "stocknext.db");

    /// <summary>应用配置。</summary>
    public static string Config { get; } = Path.Combine(Root, "config.json");

    /// <summary>Python 虚拟环境。</summary>
    public static string PythonHome { get; } = Path.Combine(Root, "python");

    /// <summary>用户脚本目录（内置脚本在程序目录 scripts，复制到这里后可自由修改）。</summary>
    public static string Scripts { get; } = Path.Combine(Root, "scripts");

    /// <summary>导出的报告。</summary>
    public static string Reports { get; } = Path.Combine(Root, "reports");

    public static bool IsPortable { get; } = File.Exists(Path.Combine(AppContext.BaseDirectory, PortableMarker));

    public static void Ensure()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Scripts);
        Directory.CreateDirectory(Reports);
    }

    /// <summary>内置脚本目录：随发布目录一起分发。</summary>
    public static string BundledScripts { get; } = Path.Combine(AppContext.BaseDirectory, "scripts");

    private static string ResolveRoot()
    {
        var appData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StockNext");
        try
        {
            var exeDirectory = AppContext.BaseDirectory;
            if (!string.IsNullOrEmpty(exeDirectory) && File.Exists(Path.Combine(exeDirectory, PortableMarker)))
                return Path.Combine(exeDirectory, "data");
        }
        catch (Exception)
        {
            // 取不到 exe 目录（极少见）就走 AppData，不影响启动。
        }

        return appData;
    }
}
