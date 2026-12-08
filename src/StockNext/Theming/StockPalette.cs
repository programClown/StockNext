using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using TKCode.Arc;

namespace StockNext.Theming;

/// <summary>
/// StockNext 的配色。只覆盖三档中性色与几处控件色，强调色交给 Arc 的
/// <see cref="ArcAccentPreset"/> 计算，深色 / 浅色各一套。
/// 涨跌色沿用 Arc 的 Danger（红涨）/ Success（绿跌），符合 A 股习惯。
/// </summary>
public static class StockPalette
{
    public static bool IsDark { get; private set; } = true;

    private static readonly Dictionary<string, string> DarkTokens = new()
    {
        ["Background"] = "#0B0F14",
        ["Surface"] = "#111720",
        ["SurfaceRaised"] = "#161E29",
        ["SurfaceMuted"] = "#0E141B",
        ["Foreground"] = "#E9EEF5",
        ["TextSecondary"] = "#9AACBE",
        ["TextMuted"] = "#64768A",
        ["Border"] = "#1E2A38",
        ["BorderSubtle"] = "#172230",
        ["BorderStrong"] = "#2C3E52",
        ["ControlGlyph"] = "#0B0F14",
        ["ControlTrack"] = "#22303F",
        ["ControlTrackHover"] = "#2C3D4F",
        ["ControlThumb"] = "#E9EEF5",
        ["ControlThumbOn"] = "#FFFFFF",
        ["ControlFill"] = "#18222E",
    };

    private static readonly Dictionary<string, string> LightTokens = new()
    {
        ["Background"] = "#F4F7FA",
        ["Surface"] = "#FFFFFF",
        ["SurfaceRaised"] = "#FFFFFF",
        ["SurfaceMuted"] = "#F8FAFC",
        ["Foreground"] = "#0F1B2A",
        ["TextSecondary"] = "#46586B",
        ["TextMuted"] = "#7A8B9D",
        ["Border"] = "#DCE5EE",
        ["BorderSubtle"] = "#EAF0F6",
        ["BorderStrong"] = "#C9D6E3",
        ["ControlGlyph"] = "#0F1B2A",
        ["ControlTrack"] = "#DDE5EE",
        ["ControlTrackHover"] = "#D0DBE6",
        ["ControlThumb"] = "#FFFFFF",
        ["ControlThumbOn"] = "#FFFFFF",
        ["ControlFill"] = "#EEF3F8",
    };

    /// <summary>把配色写进 Arc 主题；窗口第一帧之前调用，避免闪一下另一种主题。</summary>
    public static void Apply(string theme, string accent, bool compact)
    {
        var dark = theme switch
        {
            "light" => false,
            "system" => IsSystemDark(),
            _ => true
        };

        IsDark = dark;

        if (Application.Current is { } app)
            app.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;

        var preset = accent switch
        {
            "violet" => ArcAccentPreset.Violet,
            "blue" => ArcAccentPreset.Blue,
            "amber" => ArcAccentPreset.Amber,
            "orange" => ArcAccentPreset.Orange,
            "coral" => ArcAccentPreset.Coral,
            "rose" => ArcAccentPreset.Rose,
            "neutral" => ArcAccentPreset.Neutral,
            _ => ArcAccentPreset.Green
        };

        var tokens = dark ? DarkTokens : LightTokens;

        ArcTheme.Apply(themeBuilder =>
        {
            var builder = themeBuilder.Appearance(dark ? ArcAppearance.Dark : ArcAppearance.Light).Accent(preset);
            if (compact)
                builder.Compact();

            foreach (var pair in tokens)
                builder.Token(pair.Key, pair.Value);
        });
    }

    public static IReadOnlyDictionary<string, string> Tokens(bool dark) => dark ? DarkTokens : LightTokens;

    private static bool IsSystemDark()
    {
        try
        {
            var platform = Application.Current?.PlatformSettings;
            return platform?.GetColorValues().ThemeVariant == PlatformThemeVariant.Dark;
        }
        catch (Exception)
        {
            return true;
        }
    }
}
