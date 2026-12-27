using System.Numerics;

namespace Starward.Features.Screenshot;

/// <summary>
/// 检查系统报告的显示器色域能不能用于颜色转换。只做纯计算，便于单元测试。
/// <para>
/// Windows 10 22H2 上 <c>DisplayInformation.GetAdvancedColorInfo</c> 给出的坐标只有正常值的 1/1024（实测，Windows App SDK 2.7.2）。
/// 直接拿来用，看图会丢掉整个蓝色通道；写进截图时 lcms2 建不出色彩配置文件，会访问冲突、整个进程崩溃，catch 也接不住。
/// </para>
/// </summary>
internal static class MonitorPrimariesValidator
{

    /// <summary>D65 白点，sRGB、Display P3 和 BT.2020 的白色。</summary>
    private static readonly Vector2 D65 = new(0.3127f, 0.3290f);

    /// <summary>
    /// 白点离三角形的边至少要有这么远（重心坐标）。太靠边时，转换矩阵会把某个颜色通道放大几十倍。
    /// 常见显示器的三个分量都在 0.2 以上。
    /// </summary>
    private const float MinWeight = 0.05f;


    /// <summary>
    /// 色域是否可用：坐标有效，并且 D65 和显示器自己的白点都在三原色围成的三角形里。
    /// 白色落在三角形外的色域不可能属于真实的显示器。
    /// </summary>
    /// <param name="red">红色的 xy 色度坐标。</param>
    /// <param name="green">绿色的 xy 色度坐标。</param>
    /// <param name="blue">蓝色的 xy 色度坐标。</param>
    /// <param name="white">白点的 xy 色度坐标。</param>
    /// <returns>可用返回 <see langword="true"/>。</returns>
    public static bool IsUsable(Vector2 red, Vector2 green, Vector2 blue, Vector2 white)
    {
        return IsChromaticity(red) && IsChromaticity(green) && IsChromaticity(blue) && IsChromaticity(white)
            && IsInside(D65, red, green, blue) && IsInside(white, red, green, blue);
    }


    private static bool IsChromaticity(Vector2 v)
    {
        return float.IsFinite(v.X) && float.IsFinite(v.Y) && v.X > 0f && v.X < 1f && v.Y > 0f && v.Y < 1f && v.X + v.Y <= 1f;
    }


    private static bool IsInside(Vector2 point, Vector2 red, Vector2 green, Vector2 blue)
    {
        float area = Cross(green - red, blue - red);
        if (area == 0f)
        {
            return false;
        }
        float r = Cross(green - point, blue - point) / area;
        float g = Cross(blue - point, red - point) / area;
        float b = Cross(red - point, green - point) / area;
        return r >= MinWeight && g >= MinWeight && b >= MinWeight;
    }


    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

}
