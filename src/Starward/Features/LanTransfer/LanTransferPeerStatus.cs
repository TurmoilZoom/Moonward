using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 一台正在从本机接收的设备。由多条连接同时更新，界面定时读取。
/// </summary>
internal sealed class LanTransferPeerStatus
{

    private long _sentBytes;

    private long _totalBytes;

    private int _connections;

    private volatile bool _started;

    private volatile bool _completed;

    private readonly Lock _itemsLock = new();

    /// <summary>对方正在取文件列表、比对内容的项目，还没有开始传输。</summary>
    private readonly HashSet<string> _preparingItems = [];

    /// <summary>对方这次要接收的项目，按接收的顺序排列。</summary>
    private IReadOnlyList<string> _items = [];

    /// <summary>正在接收 <see cref="_items"/> 里的第几个，之前的都已收完。</summary>
    private int _currentItem;


    public LanTransferPeerStatus(string clientId, string deviceName, string address)
    {
        ClientId = clientId;
        DeviceName = deviceName;
        Address = address;
    }


    public string ClientId { get; }

    public string DeviceName { get; }

    public string Address { get; }

    /// <summary>本次已发送的文件内容，不含断点续传跳过的部分。</summary>
    public long SentBytes => Interlocked.Read(ref _sentBytes);

    /// <summary>对方本次要接收的总字节数。</summary>
    public long TotalBytes => Interlocked.Read(ref _totalBytes);

    public bool IsConnected => Volatile.Read(ref _connections) > 0;

    /// <summary>对方已开始接收。</summary>
    public bool IsStarted => _started;

    /// <summary>对方已全部收完。</summary>
    public bool IsCompleted => _completed;

    /// <summary>对方这次要接收的项目。</summary>
    public IReadOnlyList<string> ItemIds
    {
        get
        {
            lock (_itemsLock)
            {
                return _items;
            }
        }
    }


    public void AddSentBytes(long value) => Interlocked.Add(ref _sentBytes, value);

    public void AddConnection() => Interlocked.Increment(ref _connections);

    public void RemoveConnection() => Interlocked.Decrement(ref _connections);

    /// <summary>
    /// 对方开始取一项内容的文件列表，或比对其中的文件。
    /// </summary>
    public void Prepare(string itemId)
    {
        lock (_itemsLock)
        {
            _preparingItems.Add(itemId);
        }
    }

    /// <param name="totalBytes">对方要接收的总字节数。</param>
    /// <param name="itemIds">对方要接收的项目，按接收的顺序排列。</param>
    public void Begin(long totalBytes, IReadOnlyList<string> itemIds)
    {
        lock (_itemsLock)
        {
            _preparingItems.Clear();
            _items = itemIds;
            _currentItem = 0;
        }
        Interlocked.Exchange(ref _sentBytes, 0);
        Interlocked.Exchange(ref _totalBytes, totalBytes);
        _completed = false;
        _started = true;
    }

    /// <summary>
    /// 对方来取一项内容里的文件，说明排在它前面的都已收完。
    /// </summary>
    public void Advance(string itemId)
    {
        lock (_itemsLock)
        {
            for (int i = _currentItem + 1; i < _items.Count; i++)
            {
                if (_items[i] == itemId)
                {
                    _currentItem = i;
                    break;
                }
            }
        }
    }

    public void End() => _completed = true;

    /// <summary>
    /// 对方还需要这项内容：正在比对、正在接收，或排在后面等待接收。不考虑连接是否已断开。
    /// </summary>
    public bool NeedsItem(string itemId)
    {
        lock (_itemsLock)
        {
            return _preparingItems.Contains(itemId) || (_started && !_completed && _items.Skip(_currentItem).Contains(itemId));
        }
    }

}
