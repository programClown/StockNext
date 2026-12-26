using Avalonia;
using Avalonia.Threading;
using TKCode.Arc;

namespace StockNext.Services;

/// <summary>
/// 全局消息提示：把 ViewModel 里的操作结果通过 Arc 的 Toast 弹到窗口右上角。
/// 由 MainWindow 在构造时 Attach 一个宿主 Visual；未挂载（例如单元测试）时只写日志。
/// </summary>
public static class ToastService
{
    private static Visual? _host;

    public static void Attach(Visual host) => _host = host;

    public static void Success(string title, string? description = null, string? id = null) => Show(title, ToastKind.Success, description, id);

    public static void Info(string title, string? description = null, string? id = null) => Show(title, ToastKind.Info, description, id);

    public static void Warning(string title, string? description = null, string? id = null) => Show(title, ToastKind.Warning, description, id);

    public static void Error(string title, string? description = null, string? id = null) => Show(title, ToastKind.Error, description, id);

    private static void Show(string title, ToastKind kind, string? description, string? id)
    {
        if (string.IsNullOrWhiteSpace(title))
            return;

        var host = _host;
        if (host is null)
        {
            AppLog.Write($"toast {kind}: {title} {description}");
            return;
        }

        void Run()
        {
            try
            {
                // 复用同一个 id：Arc 会原地更新已有 toast，而不是叠出多条重复提示（默认按标题去重，必要时可传自定义 id）。
                var toastId = id ?? $"sn:{kind}:{title}";
                Toast.Show(host, title, kind, description, id: toastId);
            }
            catch (Exception ex)
            {
                AppLog.Write("toast failed " + ex.Message);
            }
        }

        if (Dispatcher.UIThread.CheckAccess())
            Run();
        else
            Dispatcher.UIThread.Post(Run);
    }
}
