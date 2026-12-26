namespace Starward.Features.LanTransfer;

/// <summary>
/// 传输的用途。文件（工具箱）和游戏（游戏下载）各用一组端口，可以同时共享，也不会互相搜到。
/// </summary>
internal sealed class LanTransferChannel
{

    /// <summary>与游戏无关的文件和文件夹。</summary>
    public static readonly LanTransferChannel Files = new(47653, 47654);

    /// <summary>已安装的游戏。</summary>
    public static readonly LanTransferChannel Games = new(47655, 47656);


    private LanTransferChannel(int servicePort, int discoveryPort)
    {
        ServicePort = servicePort;
        DiscoveryPort = discoveryPort;
    }


    /// <summary>发送端优先监听的 TCP 端口；被占用时改用系统分配的端口，并在发现回复里告知对方。</summary>
    public int ServicePort { get; }

    /// <summary>发送端监听的 UDP 发现端口，接收端向它广播。</summary>
    public int DiscoveryPort { get; }


    /// <summary>
    /// 这个用途下是否应该出现这类内容。对方版本更新时可能有本机不认识的种类，不能当成文件夹接收。
    /// </summary>
    public bool Accepts(LanTransferItemKind kind) => this == Games ? kind is LanTransferItemKind.Game : kind is LanTransferItemKind.File or LanTransferItemKind.Folder;

}
