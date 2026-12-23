using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Starward.Features.ScreenRecord;

/// <summary>
/// 把 MP4 写入器的输出转交给 <see cref="ReplayBuffer"/>。
/// <para/>
/// 分段式 MP4 全程只往后写，唯一的例外是结束时回到开头改总时长，那时缓冲已不需要它，直接忽略。
/// </summary>
[GeneratedComClass]
internal sealed unsafe partial class ReplayStream : IReplayStream, IAgileObject
{

    private const int E_FAIL = unchecked((int)0x80004005);
    private const int E_NOTIMPL = unchecked((int)0x80004001);
    private const int STG_E_INVALIDFUNCTION = unchecked((int)0x80030001);

    private readonly ReplayBuffer _buffer;

    private long _position;
    private long _length;


    /// <summary>缓冲无法解析写入的内容。发生后不再接收数据，写入器随后也会报错。</summary>
    public Exception? Error { get; private set; }


    public ReplayStream(ReplayBuffer buffer)
    {
        _buffer = buffer;
    }


    public int Write(byte* buffer, uint count, uint* written)
    {
        if (Error is not null)
        {
            return E_FAIL;
        }
        try
        {
            if (_position == _length)
            {
                _buffer.Append(new ReadOnlySpan<byte>(buffer, (int)count));
                _length += count;
            }
            _position += count;
            if (written != null)
            {
                *written = count;
            }
            return 0;
        }
        catch (Exception ex)
        {
            // 这里由系统的工作线程调用，异常不能逃出去
            Error = ex;
            return E_FAIL;
        }
    }


    public int Seek(long move, uint origin, ulong* newPosition)
    {
        const uint STREAM_SEEK_SET = 0, STREAM_SEEK_CUR = 1;
        _position = origin switch
        {
            STREAM_SEEK_SET => move,
            STREAM_SEEK_CUR => _position + move,
            _ => _length + move,
        };
        if (newPosition != null)
        {
            *newPosition = (ulong)_position;
        }
        return 0;
    }


    public int Stat(STATSTG* stat, uint flag)
    {
        const int STGTY_STREAM = 2;
        const uint STGM_READWRITE = 2;
        *stat = new STATSTG { Type = STGTY_STREAM, Size = _length, Mode = STGM_READWRITE };
        return 0;
    }


    public int Read(byte* buffer, uint count, uint* read) => E_NOTIMPL;

    public int SetSize(ulong size) => 0;

    public int CopyTo(nint stream, ulong count, ulong* read, ulong* written) => E_NOTIMPL;

    public int Commit(uint flags) => 0;

    public int Revert() => 0;

    public int LockRegion(ulong offset, ulong count, uint type) => STG_E_INVALIDFUNCTION;

    public int UnlockRegion(ulong offset, ulong count, uint type) => STG_E_INVALIDFUNCTION;

    public int Clone(nint* stream) => E_NOTIMPL;


    [StructLayout(LayoutKind.Sequential)]
    public struct STATSTG
    {
        public nint Name;
        public int Type;
        public long Size;
        public long ModifiedTime, CreatedTime, AccessedTime;
        public uint Mode;
        public uint LocksSupported;
        public Guid ClassId;
        public uint StateBits;
        public uint Reserved;
    }

}


/// <summary>IStream。</summary>
[GeneratedComInterface, Guid("0000000c-0000-0000-C000-000000000046")]
internal unsafe partial interface IReplayStream
{
    [PreserveSig] int Read(byte* buffer, uint count, uint* read);
    [PreserveSig] int Write(byte* buffer, uint count, uint* written);
    [PreserveSig] int Seek(long move, uint origin, ulong* newPosition);
    [PreserveSig] int SetSize(ulong size);
    [PreserveSig] int CopyTo(nint stream, ulong count, ulong* read, ulong* written);
    [PreserveSig] int Commit(uint flags);
    [PreserveSig] int Revert();
    [PreserveSig] int LockRegion(ulong offset, ulong count, uint type);
    [PreserveSig] int UnlockRegion(ulong offset, ulong count, uint type);
    [PreserveSig] int Stat(ReplayStream.STATSTG* stat, uint flag);
    [PreserveSig] int Clone(nint* stream);
}
