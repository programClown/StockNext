using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using TKCode.Arc;
using TKCode.Arc.DesignTokens;

namespace StockNext.Theming;

/// <summary>
/// 把 BadgeTone / 语义角色转成 Arc 令牌里的实际颜色（Color），供 ChartSeries.Color 等只收 Color 的地方使用。
/// 始终从当前主题令牌读取，不硬编码色值。
/// </summary>
public sealed class ArcToneColorConverter : IValueConverter
{
    public static ArcToneColorConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var kind = value switch
        {
            BadgeTone.Danger => ArcDesignTokenKind.Danger,
            BadgeTone.Success => ArcDesignTokenKind.Success,
            BadgeTone.Warning => ArcDesignTokenKind.Warning,
            BadgeTone.Info => ArcDesignTokenKind.Accent,
            _ => ArcDesignTokenKind.TextSecondary
        };
        return Resolve(kind);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    public static Color? Resolve(ArcDesignTokenKind kind)
    {
        try
        {
            if (Application.Current is { } app &&
                app.TryGetResource(ArcDesignTokens.Key(kind), app.ActualThemeVariant, out var value))
            {
                return value switch
                {
                    Color color => color,
                    ISolidColorBrush brush => brush.Color,
                    _ => null
                };
            }
        }
        catch (Exception)
        {
            // 令牌不可用时返回 null，图表使用默认系列色。
        }

        return null;
    }
}
