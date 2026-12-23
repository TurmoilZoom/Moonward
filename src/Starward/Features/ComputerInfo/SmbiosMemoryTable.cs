using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace Starward.Features.ComputerInfo;

/// <summary>
/// 一条内存。
/// </summary>
/// <param name="SizeMB">容量（MB）</param>
/// <param name="TypeName">类型，如 <c>DDR5</c>；识别不出时为空字符串</param>
/// <param name="Speed">当前运行速率（MT/s），未知为 0</param>
internal record struct MemoryModule(long SizeMB, string TypeName, int Speed);


/// <summary>
/// 从 SMBIOS 固件表里读取内存条信息（Type 17，Memory Device）。只做纯计算，单元测试直接链接本文件。
/// </summary>
internal static class SmbiosMemoryTable
{

    /// <summary><c>GetSystemFirmwareTable('RSMB')</c> 在表数据之前附加的头部长度。</summary>
    private const int RawHeaderLength = 8;

    private const byte MemoryDeviceType = 17;

    private const byte EndOfTableType = 127;


    /// <summary>
    /// 解析已插入的内存条。
    /// </summary>
    /// <param name="rawData"><c>GetSystemFirmwareTable('RSMB')</c> 返回的完整数据</param>
    /// <returns>已插入的内存条，不含空插槽；表不完整时返回已解析到的部分</returns>
    public static List<MemoryModule> Parse(ReadOnlySpan<byte> rawData)
    {
        var modules = new List<MemoryModule>();
        if (rawData.Length <= RawHeaderLength)
        {
            return modules;
        }
        ReadOnlySpan<byte> table = rawData[RawHeaderLength..];
        int offset = 0;
        while (offset + 4 <= table.Length)
        {
            byte type = table[offset];
            int length = table[offset + 1];
            // 结构长度至少包含 4 字节头部；更小说明表已损坏，继续会原地打转
            if (length < 4 || offset + length > table.Length || type == EndOfTableType)
            {
                break;
            }
            if (type == MemoryDeviceType && TryParseModule(table.Slice(offset, length), out MemoryModule module))
            {
                modules.Add(module);
            }
            // 结构后面跟着字符串区，以连续两个 0 结束
            int end = offset + length;
            while (end + 1 < table.Length && (table[end] != 0 || table[end + 1] != 0))
            {
                end++;
            }
            offset = end + 2;
        }
        return modules;
    }


    /// <summary>
    /// 描述各内存条的容量与运行速率。
    /// </summary>
    /// <param name="modules">内存条</param>
    /// <returns>例如 <c>2 × 16 GB · 3600 MT/s</c>、<c>1 × 16 GB + 1 × 8 GB</c>；没有内存条时为空字符串</returns>
    public static string Describe(IReadOnlyCollection<MemoryModule> modules)
    {
        if (modules.Count == 0)
        {
            return "";
        }
        string layout = string.Join(" + ", modules.GroupBy(x => x.SizeMB)
                                                  .OrderByDescending(x => x.Key)
                                                  .Select(x => $"{x.Count()} × {FormatSize(x.Key)}"));
        // 混插时所有内存条按最慢的一条运行
        int speed = modules.Where(x => x.Speed > 0).Select(x => x.Speed).DefaultIfEmpty(0).Min();
        return speed > 0 ? $"{layout} · {speed} MT/s" : layout;
    }


    /// <summary>
    /// 格式化内存容量。
    /// </summary>
    /// <param name="sizeMB">容量（MB）</param>
    /// <returns>例如 <c>16 GB</c>、<c>512 MB</c></returns>
    public static string FormatSize(long sizeMB)
    {
        return sizeMB >= 1024 ? FormattableString.Invariant($"{sizeMB / 1024.0:0.#} GB") : $"{sizeMB} MB";
    }


    private static bool TryParseModule(ReadOnlySpan<byte> data, out MemoryModule module)
    {
        module = default;
        // 到 Memory Type（偏移 0x12）为止是 SMBIOS 2.1 就有的字段
        if (data.Length < 0x13)
        {
            return false;
        }
        long sizeMB = GetSizeMB(data);
        byte memoryType = data[0x12];
        // 部分主板把 BIOS 芯片也登记为 Memory Device：VRAM、ROM、FLASH、EEPROM、FEPROM、EPROM 不是内存条
        if (sizeMB <= 0 || memoryType is 0x05 or (>= 0x08 and <= 0x0C))
        {
            return false;
        }
        // 优先取当前运行速率（XMP / EXPO 未开启时低于标称），旧版本的表没有该字段则用标称速率
        int speed = GetSpeed(data, 0x20, 0x58);
        if (speed == 0)
        {
            speed = GetSpeed(data, 0x15, 0x54);
        }
        module = new MemoryModule(sizeMB, GetTypeName(memoryType), speed);
        return true;
    }


    private static long GetSizeMB(ReadOnlySpan<byte> data)
    {
        ushort size = BinaryPrimitives.ReadUInt16LittleEndian(data[0x0C..]);
        switch (size)
        {
            // 0 是空插槽，0xFFFF 是未知
            case 0 or 0xFFFF:
                return 0;
            // 32 GB 及以上放不进 16 位，改记在扩展字段
            case 0x7FFF:
                return data.Length >= 0x20 ? BinaryPrimitives.ReadUInt32LittleEndian(data[0x1C..]) & 0x7FFFFFFF : 0;
            default:
                // 最高位为 1 时单位是 KB
                return (size & 0x8000) != 0 ? (size & 0x7FFF) / 1024 : size;
        }
    }


    private static int GetSpeed(ReadOnlySpan<byte> data, int offset, int extendedOffset)
    {
        if (data.Length < offset + 2)
        {
            return 0;
        }
        ushort speed = BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
        if (speed == 0xFFFF)
        {
            return data.Length >= extendedOffset + 4 ? (int)(BinaryPrimitives.ReadUInt32LittleEndian(data[extendedOffset..]) & 0x7FFFFFFF) : 0;
        }
        return speed;
    }


    private static string GetTypeName(byte memoryType) => memoryType switch
    {
        0x12 => "DDR",
        0x13 or 0x14 => "DDR2",
        0x18 => "DDR3",
        0x1A => "DDR4",
        0x1B => "LPDDR",
        0x1C => "LPDDR2",
        0x1D => "LPDDR3",
        0x1E => "LPDDR4",
        0x20 or 0x21 => "HBM",
        0x22 => "DDR5",
        0x23 => "LPDDR5",
        _ => "",
    };

}
