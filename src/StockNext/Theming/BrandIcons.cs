using Avalonia.Media;

namespace StockNext.Theming;

/// <summary>ArcIcons 之外的品牌图标（24×24 几何）。</summary>
public static class BrandIcons
{
    private const string PythonHalfPath =
        "M14.25 0c-1.03 0-2.02.09-2.95.26-.84.15-1.52.87-1.52 1.71v2.69c0 .86.69 1.56 1.55 1.56h3.08" +
        "c1.07 0 1.94.88 1.94 1.95v2.43h2.86c.98 0 1.77-.79 1.77-1.77V5.9c0-1.34-.79-2.56-2.04-3.12" +
        "C17.63 1.1 16.04 0 14.25 0zm-1.5 1.5c.41 0 .75.34.75.75s-.34.75-.75.75-.75-.34-.75-.75.34-.75.75-.75z";

    /// <summary>
    /// Python 标志：上蛇 + 绕中心 (12,12) 旋转 180° 的下蛇，合成一个 24×24 的几何，
    /// 可直接交给 Path / SidebarItem.Icon，并按 Uniform 缩放到 16px。
    /// </summary>
    public static Geometry Python { get; } = CreatePython();

    private static Geometry CreatePython()
    {
        var group = new GeometryGroup();
        group.Children.Add(StreamGeometry.Parse(PythonHalfPath));

        var bottom = StreamGeometry.Parse(PythonHalfPath);
        bottom.Transform = new RotateTransform(180, 12, 12);
        group.Children.Add(bottom);
        return group;
    }
}
