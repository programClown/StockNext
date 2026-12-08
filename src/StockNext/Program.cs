using System;
using Avalonia;
using TKCode.Arc;
using TKCode.Arc.Fonts;

namespace StockNext;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    // Avalonia 配置；设计器也会调用。
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .WithArcFonts()
            .UseArc(arc =>
                arc.UseArcControls()
                    .UseArcBlocks()
                    .UseArcAdvancedCharts()
                    .UseArcWorkflow()
                    .UseArcMarkdown()
                    // 首帧用深色 + 绿色起；真正的明暗与强调色由 StockPalette 在窗口创建前接管。
                    .WithTheme(t => t.Appearance(ArcAppearance.Dark)
                        .Accent(ArcAccentPreset.Green)
                        .Compact()))
            .LogToTrace();
}
