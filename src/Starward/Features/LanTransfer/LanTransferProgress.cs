using System.Threading;

namespace Starward.Features.LanTransfer;

internal enum LanTransferStage
{
    /// <summary>取文件列表，与本机对照大小和修改时间。</summary>
    Listing,

    /// <summary>大小相同、修改时间不同的文件，两端各算一遍校验值来比对。</summary>
    Comparing,

    Transferring,
}



/// <summary>
/// 接收进度。由多个线程更新，界面定时读取。
/// </summary>
internal sealed class LanTransferProgress
{

    private volatile LanTransferStage _stage;

    private long _totalBytes, _finishedBytes, _networkBytes;

    private int _totalFiles, _finishedFiles;

    private volatile string? _currentFile;


    public LanTransferStage Stage => _stage;

    /// <summary>当前阶段要处理的字节数。</summary>
    public long TotalBytes => Interlocked.Read(ref _totalBytes);

    public long FinishedBytes => Interlocked.Read(ref _finishedBytes);

    /// <summary>从网络上收到的文件内容，用于计算速度；不含续传时本机已有的部分。</summary>
    public long NetworkBytes => Interlocked.Read(ref _networkBytes);

    public int TotalFiles => Volatile.Read(ref _totalFiles);

    public int FinishedFiles => Volatile.Read(ref _finishedFiles);

    /// <summary>最近开始处理的文件，相对路径。</summary>
    public string? CurrentFile
    {
        get => _currentFile;
        set => _currentFile = value;
    }


    /// <summary>进入新的阶段，计数清零。</summary>
    public void Start(LanTransferStage stage, long totalBytes, int totalFiles)
    {
        Interlocked.Exchange(ref _finishedBytes, 0);
        Volatile.Write(ref _finishedFiles, 0);
        Interlocked.Exchange(ref _totalBytes, totalBytes);
        Volatile.Write(ref _totalFiles, totalFiles);
        _currentFile = null;
        _stage = stage;
    }


    public void AddFinishedBytes(long value) => Interlocked.Add(ref _finishedBytes, value);

    public void AddNetworkBytes(long value) => Interlocked.Add(ref _networkBytes, value);

    /// <summary>文件大小在传输过程中变化时修正总数。</summary>
    public void AddTotalBytes(long value) => Interlocked.Add(ref _totalBytes, value);

    public void AddFinishedFile() => Interlocked.Increment(ref _finishedFiles);

}
