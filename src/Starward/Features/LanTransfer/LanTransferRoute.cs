using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 从本机到发送端走哪条路。
/// </summary>
internal sealed class LanTransferRoute
{

    /// <param name="endPoint">发送端地址。</param>
    /// <param name="network">从哪个网络出去，<see langword="null"/> 时由系统决定。</param>
    /// <param name="isNetworkRequired">网络是用户指定的，不通时不改走别的网络。</param>
    public LanTransferRoute(IPEndPoint endPoint, LanTransferNetwork? network, bool isNetworkRequired)
    {
        EndPoint = endPoint;
        Network = network;
        IsNetworkRequired = isNetworkRequired;
    }


    public IPEndPoint EndPoint { get; }

    public LanTransferNetwork? Network { get; }

    public bool IsNetworkRequired { get; }


    /// <summary>
    /// 连接时使用的本机地址。每次连接都重新查询，网线拔插后地址可能已经变了。
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns><see langword="null"/> 表示由系统决定。</returns>
    /// <exception cref="LanTransferException">用户指定的网络没有连接。</exception>
    public async Task<IPAddress?> GetLocalAddressAsync(CancellationToken cancellationToken)
    {
        if (Network is null)
        {
            return null;
        }
        LanTransferNetwork? current = Network.FindIn(await Task.Run(LanTransferNetwork.GetAll, cancellationToken).ConfigureAwait(false));
        if (current is null && IsNetworkRequired)
        {
            throw new LanTransferException(LanTransferErrorKind.ConnectFailed, "The selected network is disconnected.");
        }
        return current?.Address;
    }


    /// <summary>
    /// 计算机名可能对应多个地址，每块网卡一个。挑出最快的那条路。
    /// </summary>
    /// <param name="addresses">对方的地址。</param>
    /// <param name="networks">可以使用的网络，优先的在前。</param>
    /// <returns>都不在同一网段时为 <see langword="null"/>。</returns>
    public static IPAddress? SelectAddress(IReadOnlyCollection<IPAddress> addresses, IEnumerable<LanTransferNetwork> networks)
    {
        return networks.Select(network => addresses.FirstOrDefault(network.Contains)).FirstOrDefault(x => x is not null);
    }

}
