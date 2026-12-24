using System;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 计算面板在游戏画面里的位置。只做纯计算，单元测试直接链接本文件。
/// </summary>
internal static class PerformanceOverlayPlacement
{

    /// <summary>
    /// 计算面板左上角在游戏画面里的坐标，单位都是物理像素。
    /// </summary>
    /// <param name="clientWidth">游戏画面宽度。</param>
    /// <param name="clientHeight">游戏画面高度。</param>
    /// <param name="width">面板宽度。</param>
    /// <param name="height">面板高度。</param>
    /// <param name="marginX">与左右边缘的距离，水平居中时不起作用。</param>
    /// <param name="marginY">与上下边缘的距离。</param>
    /// <param name="position">位置。</param>
    /// <param name="topCenterReserved">顶部中间被录制中标识占用的高度，没有时为 0。只影响顶部居中。</param>
    /// <returns>相对游戏画面左上角的坐标。边距大到放不下时退回来，面板始终完整地留在画面里。</returns>
    public static (int X, int Y) GetOffset(int clientWidth, int clientHeight, int width, int height, int marginX, int marginY, PerformanceOverlayPosition position, int topCenterReserved)
    {
        int x = position switch
        {
            PerformanceOverlayPosition.TopLeft or PerformanceOverlayPosition.BottomLeft => marginX,
            PerformanceOverlayPosition.TopRight or PerformanceOverlayPosition.BottomRight => clientWidth - width - marginX,
            _ => (clientWidth - width) / 2,
        };
        int y = position switch
        {
            PerformanceOverlayPosition.TopLeft or PerformanceOverlayPosition.TopRight => marginY,
            PerformanceOverlayPosition.TopCenter => marginY + topCenterReserved,
            _ => clientHeight - height - marginY,
        };
        return (Math.Clamp(x, 0, Math.Max(0, clientWidth - width)), Math.Clamp(y, 0, Math.Max(0, clientHeight - height)));
    }


    /// <summary>
    /// 面板比游戏画面还大时要缩小多少。
    /// </summary>
    /// <param name="width">面板按所选大小排版后的宽度。</param>
    /// <param name="height">面板按所选大小排版后的高度。</param>
    /// <param name="maxWidth">可用宽度。</param>
    /// <param name="maxHeight">可用高度。</param>
    /// <returns>缩放比例，放得下时为 1。</returns>
    public static double GetFitScale(double width, double height, double maxWidth, double maxHeight)
    {
        double scale = 1;
        if (width > maxWidth && maxWidth > 0)
        {
            scale = maxWidth / width;
        }
        if (height > maxHeight && maxHeight > 0)
        {
            scale = Math.Min(scale, maxHeight / height);
        }
        return scale;
    }

}
