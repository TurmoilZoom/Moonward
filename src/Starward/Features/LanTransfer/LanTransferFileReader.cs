using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 按顺序读取文件的一段，处理当前这块的同时提前读下一块。同一块机械硬盘上的读取排队进行，免得磁头在几个文件之间来回移动。
/// </summary>
internal sealed class LanTransferFileReader : IAsyncDisposable
{

    /// <summary>
    /// 机械硬盘上每次轮到时读取的大小，太小时大部分时间花在移动磁头上。
    /// 实测 4 台设备读同一块 SATA 硬盘上的不同文件：不排队时合计 60 多 MB/s，排队且每次 8 MB 时 110 MB/s；16 MB 只再快一成，占用的内存却翻倍。
    /// </summary>
    private const int RotationalBlockSize = 8 << 20;

    /// <summary>每块机械硬盘一个，同一时间只有一处在读。</summary>
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> _diskQueues = new();


    private readonly FileStream _file;

    private readonly SemaphoreSlim? _diskQueue;

    private readonly int _blockSize;

    private readonly CancellationTokenSource _cts;

    /// <summary>轮流使用：一块交给调用者处理时，另一块用来提前读。</summary>
    private readonly byte[]?[] _buffers = new byte[]?[2];

    private int _index;

    private Task<int>? _next;

    private long _remaining;


    /// <param name="file">从当前位置开始读取，读完之前不能用作别的用途。</param>
    /// <param name="length">读取的长度。</param>
    /// <param name="diskId">文件所在机械硬盘的标识，不在机械硬盘上时为 <see langword="null"/>，不排队。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public LanTransferFileReader(FileStream file, long length, string? diskId, CancellationToken cancellationToken)
    {
        _file = file;
        _remaining = length;
        _diskQueue = diskId is null ? null : _diskQueues.GetOrAdd(diskId, _ => new SemaphoreSlim(1, 1));
        _blockSize = (int)Math.Min(diskId is null ? LanTransferProtocol.BufferSize : RotationalBlockSize, length);
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    }


    /// <summary>
    /// 以共享方式打开文件，游戏或其他软件仍可以读写它。
    /// </summary>
    public static FileStream Open(string path) => new(path, new FileStreamOptions
    {
        Mode = FileMode.Open,
        Access = FileAccess.Read,
        Share = FileShare.ReadWrite | FileShare.Delete,
        Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
        BufferSize = 0,
    });


    /// <summary>
    /// 从当前位置读取 <paramref name="length"/> 字节，计入校验值。
    /// </summary>
    /// <exception cref="EndOfStreamException">文件没有这么长。</exception>
    public static async Task AppendToHashAsync(FileStream file, IncrementalHash hash, long length, string? diskId, CancellationToken cancellationToken)
    {
        await using var reader = new LanTransferFileReader(file, length, diskId, cancellationToken);
        while (await reader.ReadAsync().ConfigureAwait(false) is { Length: > 0 } block)
        {
            hash.AppendData(block.Span);
        }
    }


    /// <summary>
    /// 读取下一块。
    /// </summary>
    /// <returns>读到的内容，下次调用之前有效；读完时为空。</returns>
    /// <exception cref="EndOfStreamException">文件没有这么长。</exception>
    public async ValueTask<ReadOnlyMemory<byte>> ReadAsync()
    {
        int index = _index;
        int length = await (_next ?? ReadBlockAsync(index)).ConfigureAwait(false);
        _index = 1 - index;
        _next = _remaining > 0 ? ReadBlockAsync(_index) : Task.FromResult(0);
        return _buffers[index].AsMemory(0, length);
    }


    private async Task<int> ReadBlockAsync(int index)
    {
        int length = (int)Math.Min(_blockSize, _remaining);
        if (length == 0)
        {
            return 0;
        }
        _remaining -= length;
        byte[] buffer = _buffers[index] ??= ArrayPool<byte>.Shared.Rent(_blockSize);
        if (_diskQueue is not null)
        {
            await _diskQueue.WaitAsync(_cts.Token).ConfigureAwait(false);
        }
        try
        {
            int read = await _file.ReadAtLeastAsync(buffer.AsMemory(0, length), length, false, _cts.Token).ConfigureAwait(false);
            return read == length ? length : throw new EndOfStreamException($"The file is shorter than expected: {_file.Name}");
        }
        finally
        {
            _diskQueue?.Release();
        }
    }


    /// <summary>
    /// 停止读取，不关闭文件。
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_next is not null)
        {
            // 还在往缓冲区里写，结束之后才能归还
            await ((Task)_next).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        _cts.Dispose();
        foreach (byte[]? buffer in _buffers)
        {
            if (buffer is not null)
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }

}
