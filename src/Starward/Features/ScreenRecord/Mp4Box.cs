using System;
using System.Buffers.Binary;
using System.IO;

namespace Starward.Features.ScreenRecord;

/// <summary>MP4 的基本单元：4 字节长度 + 4 字节类型 + 内容，内容里可以再嵌套。这里只有即时回放和视频剪辑用得到的部分。</summary>
internal static class Mp4Box
{

    public const uint FTYP = 0x66747970, MOOV = 0x6D6F6F76, MOOF = 0x6D6F6F66, MDAT = 0x6D646174;
    public const uint MVHD = 0x6D766864, TRAK = 0x7472616B, TKHD = 0x746B6864, MDIA = 0x6D646961, MDHD = 0x6D646864, HDLR = 0x68646C72;
    public const uint MINF = 0x6D696E66, STBL = 0x7374626C, STSD = 0x73747364, STTS = 0x73747473, CTTS = 0x63747473;
    public const uint STSS = 0x73747373, STSC = 0x73747363, STSZ = 0x7374737A, STCO = 0x7374636F, CO64 = 0x636F3634;
    public const uint EDTS = 0x65647473, ELST = 0x656C7374, TREF = 0x74726566;
    public const uint MVEX = 0x6D766578, TREX = 0x74726578, TRAF = 0x74726166, TFHD = 0x74666864, TFDT = 0x74666474, TRUN = 0x7472756E;


    /// <summary>读出开头的一个子 box，并从 <paramref name="data"/> 里移除。</summary>
    /// <param name="data">若干首尾相接的 box。</param>
    /// <param name="type">类型。</param>
    /// <param name="body">内容。</param>
    /// <returns>没有更多 box 时返回 false。</returns>
    /// <exception cref="InvalidDataException">长度超出范围。</exception>
    public static bool TryRead(scoped ref ReadOnlySpan<byte> data, out uint type, out ReadOnlySpan<byte> body)
    {
        type = 0;
        body = default;
        if (data.Length < 8)
        {
            return false;
        }
        uint size = U32(data, 0);
        if (size < 8 || size > data.Length)
        {
            throw new InvalidDataException($"Unexpected MP4 box size {size}.");
        }
        type = U32(data, 4);
        body = data[8..(int)size];
        data = data[(int)size..];
        return true;
    }


    /// <summary>找第一个指定类型的子 box，返回它的内容；没有时返回空。</summary>
    public static ReadOnlySpan<byte> Find(ReadOnlySpan<byte> data, uint type)
    {
        while (TryRead(ref data, out uint current, out ReadOnlySpan<byte> body))
        {
            if (current == type)
            {
                return body;
            }
        }
        return default;
    }


    public static uint U32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data[offset..]);

}


/// <summary>依次写出 box，长度在结束时回填。</summary>
internal sealed class Mp4BoxWriter
{

    private readonly MemoryStream _stream = new();


    public byte[] ToArray() => _stream.ToArray();


    /// <summary>开始一个 box。</summary>
    /// <returns>起始位置，传给 <see cref="End"/>。</returns>
    public long Begin(uint type)
    {
        long start = _stream.Position;
        U32(0);
        U32(type);
        return start;
    }


    /// <summary>结束一个 box。</summary>
    /// <param name="start"><see cref="Begin"/> 的返回值。</param>
    public void End(long start)
    {
        long end = _stream.Position;
        _stream.Position = start;
        U32((uint)(end - start));
        _stream.Position = end;
    }


    /// <summary>写一个内容已知的 box。</summary>
    public void Box(uint type, ReadOnlySpan<byte> body)
    {
        long start = Begin(type);
        _stream.Write(body);
        End(start);
    }


    public void U32(uint value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buffer, value);
        _stream.Write(buffer);
    }

}
