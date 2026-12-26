namespace Starward.Features.LanTransfer;

internal static class LanTransferFormat
{

    /// <summary>
    /// 文件大小的显示文字。传输的可能是很小的文件，不能像游戏那样只精确到 MB。
    /// </summary>
    public static string Size(long bytes)
    {
        const double KB = 1 << 10, MB = 1 << 20, GB = 1 << 30;
        return bytes switch
        {
            >= 1 << 30 => $"{bytes / GB:F2} GB",
            >= 1 << 20 => $"{bytes / MB:F1} MB",
            _ => $"{bytes / KB:F1} KB",
        };
    }


    /// <summary>
    /// 网络的显示文字：网卡名和链路速度，速度未知时只有网卡名。
    /// </summary>
    public static string Network(LanTransferNetwork network)
    {
        return network.Speed switch
        {
            >= 1_000_000_000 => $"{network.Name}  ·  {network.Speed / 1e9:0.#} Gbps",
            >= 1_000_000 => $"{network.Name}  ·  {network.Speed / 1e6:0} Mbps",
            _ => network.Name,
        };
    }

}
