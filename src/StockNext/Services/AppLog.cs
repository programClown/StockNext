using StockNext.Storage;

namespace StockNext.Services;

/// <summary>启动与后台任务的轻量诊断日志，写到数据目录 logs\app.log，便于发布后排查。</summary>
public static class AppLog
{
    private static readonly object Gate = new();

    public static void Write(string message)
    {
        try
        {
            StoragePaths.Ensure();
            lock (Gate)
            {
                File.AppendAllText(Path.Combine(StoragePaths.Logs, "app.log"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch (Exception)
        {
            // 日志写不进去不影响程序。
        }
    }
}
