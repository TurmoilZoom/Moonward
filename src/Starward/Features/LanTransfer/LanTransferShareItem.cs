using System;
using System.Collections.Generic;
using System.Threading;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 发送端共享的一项内容。
/// </summary>
internal sealed class LanTransferShareItem
{

    private volatile bool _isBusy;

    private int _revision;

    private CancellationTokenSource _busyCancellation = new();


    public LanTransferShareItem(LanTransferItemKind kind, string name, string path)
    {
        Kind = kind;
        Name = name;
        Path = path;
    }


    /// <summary>对方用它指代这项内容，不会看到本机路径。</summary>
    public string Id { get; } = Guid.NewGuid().ToString("N");

    public LanTransferItemKind Kind { get; }

    /// <summary>显示名；<see cref="LanTransferItemKind.File"/> 和 <see cref="LanTransferItemKind.Folder"/> 时也是对方保存用的名字。</summary>
    public string Name { get; }

    /// <summary>文件，或文件夹的完整路径。</summary>
    public string Path { get; }

    public string? GameBiz { get; init; }

    public string? GameVersion { get; set; }

    /// <summary>崩坏3国际服同一 <see cref="GameBiz"/> 下还分几个区服，用它区分。</summary>
    public string? GameId { get; set; }

    /// <summary>所在机械硬盘的标识，不在机械硬盘上时为 <see langword="null"/>。同一块硬盘上的读取要排队。</summary>
    public string? DiskId { get; init; }

    /// <summary>总大小，还没统计完时为 <see langword="null"/>。</summary>
    public long? TotalBytes { get; set; }

    /// <summary>
    /// 最近一次列给对方的文件。对方只能按这里有的路径取文件，不会拿对方给的字符串去拼路径。
    /// </summary>
    public IReadOnlyDictionary<string, LanTransferFile>? Files { get; set; }

    /// <summary>文件正在被本机改动（例如更新游戏），暂时不发送。</summary>
    public bool IsBusy => _isBusy;

    /// <summary>每次暂停发送时加一。对方手里的文件列表是之前的就不能继续取，否则会把新旧两个版本混在一起。</summary>
    public int Revision => Volatile.Read(ref _revision);

    /// <summary>暂停发送时取消，放开正在读取的文件。要先取得它再检查 <see cref="IsBusy"/>，否则可能错过刚好在中间发生的暂停。</summary>
    public CancellationToken BusyToken => Volatile.Read(ref _busyCancellation).Token;


    /// <summary>
    /// 暂停或恢复发送这项内容，正在进行的发送立即中断。
    /// </summary>
    /// <param name="value">是否暂停。</param>
    public void SetBusy(bool value)
    {
        if (_isBusy == value)
        {
            return;
        }
        _isBusy = value;
        if (value)
        {
            Interlocked.Increment(ref _revision);
            // 由界面线程调用，关闭连接的工作不要在这里做
            _ = Interlocked.Exchange(ref _busyCancellation, new CancellationTokenSource()).CancelAsync();
        }
    }

}
