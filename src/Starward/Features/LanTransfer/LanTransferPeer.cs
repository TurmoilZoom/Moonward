using System.Net;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 局域网里一台正在共享的设备。
/// </summary>
/// <remarks>
/// 列表模板用它作 x:DataType，XAML 生成的类型信息会为可写属性生成赋值代码，
/// 所以公开的属性只读、由构造函数赋值，不能用 required / init。
/// </remarks>
public sealed class LanTransferPeer
{

    internal LanTransferPeer(string? shareId, string deviceName, IPEndPoint endPoint, string? appVersion, bool isOpen, LanTransferNetwork network)
    {
        ShareId = shareId;
        DeviceName = deviceName;
        EndPoint = endPoint;
        AppVersion = appVersion;
        IsOpen = isOpen;
        Network = network;
    }


    /// <summary>对方这一次共享的标识，从不同网络搜到同一台设备时相同。</summary>
    internal string? ShareId { get; }

    public string DeviceName { get; }

    public IPEndPoint EndPoint { get; }

    public string? AppVersion { get; }

    /// <summary>不用输入验证码就能连接。</summary>
    internal bool IsOpen { get; }

    /// <summary>从本机的哪个网络搜到的。</summary>
    internal LanTransferNetwork Network { get; }

    /// <summary>列表第二行：对方地址、经过的本机网络与对方版本。</summary>
    public string Description
    {
        get
        {
            string text = $"{EndPoint.Address}  ·  {LanTransferFormat.Network(Network)}";
            return string.IsNullOrWhiteSpace(AppVersion) ? text : $"{text}  ·  v{AppVersion}";
        }
    }

}
