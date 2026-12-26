using System;
using System.IO;
using System.Threading;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 游戏目录在局域网传输方面的状态。
/// </summary>
internal enum LanTransferFolderState
{
    None,

    /// <summary>正在接收，文件随时会被替换。</summary>
    Receiving,

    /// <summary>上次没有收完，已经替换了一部分文件，新旧文件混在一起。</summary>
    Incomplete,
}



/// <summary>
/// 接收游戏时放在游戏目录里的标记文件。用文件而不是内存里的状态：从快捷方式启动游戏时可能是另一个进程，
/// 软件异常退出后也要知道上次没有收完。
/// </summary>
/// <remarks>
/// 接收期间一直占用这个文件，别的进程打不开就说明正在接收；进程结束后系统自动放开。
/// 替换第一个文件之前写入一个字节，收完后删除，所以没有被占用又不为空时就是没有收完。
/// </remarks>
internal sealed class LanTransferMarker : IDisposable
{

    /// <summary>用没收完的文件的扩展名，发送游戏时会跳过它。</summary>
    internal const string FileName = "moonward_lan_transfer" + LanTransferPath.PartialExtension;

    private const int ERROR_SHARING_VIOLATION = unchecked((int)0x80070020);

    private readonly string _path;

    private readonly FileStream _stream;

    private readonly Lock _lock = new();

    private bool _completed;


    private LanTransferMarker(string path, FileStream stream)
    {
        _path = path;
        _stream = stream;
        IsIncomplete = stream.Length > 0;
    }


    /// <summary>已经替换过文件，还没有全部收完。</summary>
    public bool IsIncomplete { get; private set; }


    /// <summary>
    /// 占用一个游戏目录，用完后 Dispose。
    /// </summary>
    /// <param name="folder">已经存在的游戏目录。</param>
    /// <exception cref="LanTransferException">正在往这个目录接收，或没有写入权限。</exception>
    public static LanTransferMarker Acquire(string folder)
    {
        string path = Path.Join(folder, FileName);
        for (int retry = 0; ; retry++)
        {
            try
            {
                return new LanTransferMarker(path, new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 1));
            }
            // 可能只是别处正在查询状态，马上就会放开
            catch (IOException ex) when (ex.HResult == ERROR_SHARING_VIOLATION && retry < 3)
            {
                Thread.Sleep(50);
            }
            catch (IOException ex)
            {
                throw new LanTransferException(ex.HResult == ERROR_SHARING_VIOLATION ? LanTransferErrorKind.TargetBusy : LanTransferErrorKind.Failed, ex.Message, ex) { LocalPath = folder };
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new LanTransferException(LanTransferErrorKind.AccessDenied, ex.Message, ex) { LocalPath = folder };
            }
        }
    }


    /// <summary>
    /// 即将替换文件。必须在替换之前调用，多条连接可以同时调用。
    /// </summary>
    /// <exception cref="IOException">写入失败，此时不能继续替换。</exception>
    public void SetIncomplete()
    {
        lock (_lock)
        {
            if (!IsIncomplete)
            {
                _stream.WriteByte(1);
                _stream.Flush(true);
                IsIncomplete = true;
            }
        }
    }


    /// <summary>
    /// 全部收完。
    /// </summary>
    public void SetCompleted()
    {
        lock (_lock)
        {
            IsIncomplete = false;
            _completed = true;
        }
        Dispose();
    }


    /// <summary>
    /// 不再占用。没有替换过文件，或已经收完时删除标记。
    /// </summary>
    public void Dispose()
    {
        _stream.Dispose();
        if (_completed || !IsIncomplete)
        {
            TryDelete(_path);
        }
    }


    /// <summary>
    /// 查询游戏目录的状态。只打开一次文件，可以在界面线程调用。
    /// </summary>
    /// <param name="folder">游戏目录，不存在时为 <see cref="LanTransferFolderState.None"/>。</param>
    public static LanTransferFolderState GetState(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return LanTransferFolderState.None;
        }
        string path = Path.Join(folder, FileName);
        if (!File.Exists(path))
        {
            return LanTransferFolderState.None;
        }
        try
        {
            // 不允许别人写入，接收端正在占用时会打不开
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1);
            return stream.Length > 0 ? LanTransferFolderState.Incomplete : LanTransferFolderState.None;
        }
        catch (IOException ex) when (ex.HResult == ERROR_SHARING_VIOLATION)
        {
            return LanTransferFolderState.Receiving;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return LanTransferFolderState.None;
        }
    }


    /// <summary>
    /// 去掉「没有收完」的标记，收到一半的文件留着，之后还可以继续接收。正在接收时不受影响。
    /// </summary>
    /// <param name="folder">游戏目录。</param>
    public static void Clear(string folder) => TryDelete(Path.Join(folder, FileName));


    /// <summary>
    /// 官方清单已经检查过文件，不会再继续接收：去掉「没有收完」的标记，并删除收到一半的文件。没有标记时什么也不做。
    /// </summary>
    /// <param name="folder">游戏目录。</param>
    public static void ClearIncomplete(string folder)
    {
        if (GetState(folder) is LanTransferFolderState.Incomplete)
        {
            try
            {
                LanTransferPath.DeletePartialFiles(folder, $"*{LanTransferPath.PartialExtension}", true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            Clear(folder);
        }
    }


    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        // 正在被占用，或目录已经不存在
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

}
