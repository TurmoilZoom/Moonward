using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 发送页里一台正在接收的设备。
/// </summary>
public sealed partial class LanTransferPeerItem : ObservableObject
{

    /// <summary>接收端偶尔会换一条连接，断开超过这么久才算真的断开。</summary>
    private static readonly TimeSpan DisconnectedDelay = TimeSpan.FromSeconds(5);

    private readonly LanTransferSpeedMeter _speed = new();

    private DateTime _lastConnected = DateTime.UtcNow;


    internal LanTransferPeerItem(LanTransferPeerStatus status)
    {
        Status = status;
    }


    internal LanTransferPeerStatus Status { get; }

    public string DeviceName => Status.DeviceName;

    public string Address => Status.Address;

    public string StateText { get; private set => SetProperty(ref field, value); } = "";

    public double ProgressValue { get; private set => SetProperty(ref field, value); }

    public bool ShowProgress { get; private set => SetProperty(ref field, value); }

    /// <summary>停止共享后只留着看结果，不能再断开。</summary>
    public bool CanDisconnect { get; set => SetProperty(ref field, value); } = true;

    /// <summary>正在向这台设备发送。</summary>
    public bool IsTransferring { get; private set; }

    /// <summary>这台设备已全部收完。</summary>
    public bool IsCompleted { get; private set; }

    private bool _isConnected;


    /// <summary>
    /// 这台设备还连接着，并且还需要这项内容。
    /// </summary>
    internal bool NeedsItem(LanTransferShareItem item) => _isConnected && Status.NeedsItem(item.Id);


    /// <summary>
    /// 定时读取最新进度，须在界面线程调用。
    /// </summary>
    public void Update()
    {
        DateTime now = DateTime.UtcNow;
        if (Status.IsConnected)
        {
            _lastConnected = now;
        }
        _isConnected = now - _lastConnected < DisconnectedDelay;
        long sent = Status.SentBytes, total = Math.Max(Status.TotalBytes, sent);
        long speed = _speed.Update(sent);
        IsCompleted = Status.IsCompleted;
        IsTransferring = Status.IsStarted && !IsCompleted && _isConnected;
        ShowProgress = IsTransferring;
        ProgressValue = total > 0 ? sent * 100d / total : 0;
        if (IsCompleted)
        {
            StateText = sent > 0 ? $"{Lang.DownloadGamePage_Finished}  ·  {LanTransferFormat.Size(sent)}" : Lang.DownloadGamePage_Finished;
        }
        else if (IsTransferring)
        {
            StateText = $"{LanTransferFormat.Size(sent)} / {LanTransferFormat.Size(total)}  ·  {LanTransferFormat.Size(speed)}/s";
        }
        else if (Status.IsStarted)
        {
            StateText = $"{Lang.LanTransfer_PeerDisconnected}  ·  {LanTransferFormat.Size(sent)} / {LanTransferFormat.Size(total)}";
        }
        else
        {
            StateText = Lang.LanTransfer_PeerConnected;
        }
    }

}
