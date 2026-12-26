namespace Starward.Features.LanTransfer;

/// <summary>
/// 网络选择列表里的一项。
/// </summary>
public sealed class LanTransferNetworkItem
{

    /// <param name="network">网络，<see langword="null"/> 表示自动。</param>
    /// <param name="isConnected">网络当前可用。</param>
    internal LanTransferNetworkItem(LanTransferNetwork? network, bool isConnected)
    {
        Network = network;
        if (network is null)
        {
            Text = Lang.LanTransfer_NetworkAuto;
        }
        else
        {
            Text = isConnected ? $"{LanTransferFormat.Network(network)}  ·  {network.Address}" : $"{network.Name}  ·  {Lang.LanTransfer_PeerDisconnected}";
        }
    }


    internal LanTransferNetwork? Network { get; }

    public string Text { get; }

}
