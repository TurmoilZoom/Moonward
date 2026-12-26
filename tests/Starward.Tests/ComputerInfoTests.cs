using Starward.Features.ComputerInfo;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Starward.Tests;

public class ComputerInfoTests
{

    [Theory]
    [InlineData("12th Gen Intel(R) Core(TM) i5-12600KF", "12th Gen Intel Core i5-12600KF")]
    [InlineData("Intel(R) Core(TM) i7-9750H CPU @ 2.60GHz", "Intel Core i7-9750H")]
    [InlineData("AMD Ryzen 7 7800X3D 8-Core Processor           ", "AMD Ryzen 7 7800X3D 8-Core Processor")]
    [InlineData("Snapdragon(R) X Elite - X1E80100 - Qualcomm(R) Oryon(TM) CPU", "Snapdragon X Elite - X1E80100 - Qualcomm Oryon")]
    [InlineData(null, "")]
    public void CleanProcessorName(string? name, string expected)
    {
        Assert.Equal(expected, ComputerInfoText.CleanProcessorName(name));
    }


    [Fact]
    public void RemoveTrademarks()
    {
        Assert.Equal("Intel UHD Graphics", ComputerInfoText.RemoveTrademarks("Intel(R) UHD Graphics"));
        Assert.Equal("AMD Radeon Graphics", ComputerInfoText.RemoveTrademarks("AMD Radeon(TM) Graphics"));
        Assert.Equal("NVIDIA GeForce RTX 4060 Laptop GPU", ComputerInfoText.RemoveTrademarks("NVIDIA GeForce RTX 4060 Laptop GPU"));
    }


    [Theory]
    [InlineData(3700, "3.7 GHz")]
    [InlineData(2803, "2.8 GHz")]
    [InlineData(3686, "3.7 GHz")]
    [InlineData(2496, "2.5 GHz")]
    [InlineData(2995, "3 GHz")]
    [InlineData(0, "")]
    public void FormatFrequency(int mhz, string expected)
    {
        Assert.Equal(expected, ComputerInfoText.FormatFrequency(mhz));
    }


    [Theory]
    [InlineData("NVIDIA GeForce RTX 5060 Ti", "32.0.16.1088", "610.88")]
    [InlineData("NVIDIA GeForce RTX 4060", "32.0.15.9186", "591.86")]
    [InlineData("AMD Radeon RX 7800 XT", "32.0.21013.1000", "32.0.21013.1000")]
    [InlineData("NVIDIA GeForce RTX 4060", null, "")]
    public void FormatDriverVersion(string gpu, string? version, string expected)
    {
        Assert.Equal(expected, ComputerInfoText.FormatDriverVersion(gpu, version));
    }


    [Theory]
    [InlineData(16_859_004_928UL, "16 GB")]
    [InlineData(6_283_067_392UL, "6 GB")]
    // Intel 核显固定划走的 128 MB 不算显存
    [InlineData(134_217_728UL, "")]
    [InlineData(0UL, "")]
    public void FormatVideoMemory(ulong bytes, string expected)
    {
        Assert.Equal(expected, ComputerInfoText.FormatVideoMemory(bytes));
    }


    [Theory]
    [InlineData(1_024_209_543_168L, "953.9 GB")]
    [InlineData(4_000_787_030_016L, "3.64 TB")]
    public void FormatDiskSize(long bytes, string expected)
    {
        Assert.Equal(expected, ComputerInfoText.FormatDiskSize(bytes));
    }


    [Theory]
    [InlineData(180, new[] { 60, 120, 144, 180 }, null)]
    [InlineData(60, new[] { 60, 120, 144, 180 }, 180)]
    // 实际是 143.86 Hz、59.94 Hz，系统取整后列为 144、60
    [InlineData(143.86, new[] { 60, 144 }, null)]
    [InlineData(59.94, new[] { 59, 60 }, null)]
    [InlineData(60, new int[0], null)]
    public void GetHigherRefreshRate(double current, int[] supported, int? expected)
    {
        Assert.Equal(expected, ComputerInfoText.GetHigherRefreshRate(current, supported));
    }


    [Theory]
    // 支持 HDR 与广色域，当前是 SDR
    [InlineData(0b1010001u, 0, false)]
    [InlineData(0b1110011u, 2, true)]
    // 只支持广色域，关闭和开启时都不算 HDR
    [InlineData(0b1000001u, 0, null)]
    [InlineData(0b11000011u, 1, null)]
    [InlineData(0u, 0, null)]
    public void GetHdrState(uint flags, int activeColorMode, bool? expected)
    {
        Assert.Equal(expected, ComputerInfoText.GetHdrState(flags, activeColorMode));
    }


    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("VRROptimizeEnable=0;", null)]
    [InlineData("AutoHDREnable=1;", null)]
    [InlineData("SwapEffectUpgradeEnable=9;", null)]
    [InlineData("SwapEffectUpgradeEnable=1;", true)]
    [InlineData("SwapEffectUpgradeEnable=2;", true)]
    [InlineData("VRROptimizeEnable=0;SwapEffectUpgradeEnable=1;AutoHDREnable=0;", true)]
    [InlineData("SwapEffectUpgradeEnable=0;", false)]
    [InlineData("SwapEffectUpgradeEnable=0", false)]
    [InlineData("SwapEffectUpgradeEnable=;", false)]
    [InlineData("swapeffectupgradeenable=0;", false)]
    [InlineData("AutoHDREnable=1;SwapEffectUpgradeEnable=0;", false)]
    public void GetWindowedGameOptimization(string? settings, bool? expected)
    {
        Assert.Equal(expected, ComputerInfoText.GetWindowedGameOptimization(settings));
    }


    [Fact]
    public void BiosText()
    {
        Assert.Equal("2024-04-02", ComputerInfoText.FormatBiosDate("04/02/2024"));
        Assert.Equal("", ComputerInfoText.FormatBiosDate(null));
        Assert.Null(ComputerInfoText.NormalizeBiosText("To be filled by O.E.M."));
        Assert.Null(ComputerInfoText.NormalizeBiosText("  "));
        Assert.Equal("82WM", ComputerInfoText.NormalizeBiosText(" 82WM "));
        Assert.Equal("a · b", ComputerInfoText.Join("a", null, "", "b"));
    }


    // 联想：产品名是机型代码，市场名称在系列里
    [InlineData("LENOVO", "82WM", "Legion Pro 5 16IRX8", "LNVNB161216", true, "Legion Pro 5 16IRX8", "LENOVO · 82WM")]
    [InlineData("ASUSTeK COMPUTER INC.", "ROG Strix G614JV_G614JV", "ROG Strix", "G614JV", true, "ROG Strix G614JV_G614JV", "ASUSTeK COMPUTER INC. · ROG Strix")]
    // 微软：整机、主板、系列型号相同
    [InlineData("Microsoft Corporation", "Surface Laptop 5", "Surface Laptop 5", "Surface Laptop 5", true, "Surface Laptop 5", "Microsoft Corporation")]
    // 组装机：主板厂商填了主板型号，或留着占位文字
    [InlineData("Colorful Technology And Development Co.,LTD", "CVN B760M FROZEN WIFI", null, "CVN B760M FROZEN WIFI", false, null, null)]
    [InlineData("System manufacturer", "System Product Name", "To be filled by O.E.M.", "PRIME B550M-A", false, null, null)]
    [Theory]
    public void DescribeDeviceModel(string? manufacturer, string? product, string? family, string? board, bool isMobile, string? name, string? detail)
    {
        ComputerInfoItem? item = ComputerInfoText.DescribeDeviceModel(manufacturer, product, family, board, isMobile);
        Assert.Equal(name, item?.Name);
        Assert.Equal(detail, item?.Detail);
    }


    [Fact]
    public void GraphicsAdapter_Laptop_DiscreteFirstAndVirtualRemoved()
    {
        GraphicsAdapter intel = new("Intel(R) Iris(R) Xe Graphics", "31.0.101.4502", @"PCI\VEN_8086&DEV_A7A0&SUBSYS_3B6D17AA&REV_04\3&11583659&0&10");
        GraphicsAdapter nvidia = new("NVIDIA GeForce RTX 4060 Laptop GPU", "32.0.15.9186", @"PCI\VEN_10DE&DEV_28E0&SUBSYS_3B6D17AA&REV_A1\4&2283F625&0&0008");
        GraphicsAdapter virtualDisplay = new("Parsec Virtual Display Adapter", "0.45.0.0", @"ROOT\DISPLAY\0000");
        var memory = new Dictionary<(uint, uint), ulong> { [(0x8086, 0xA7A0)] = 134_217_728, [(0x10DE, 0x28E0)] = 8_321_499_136 };
        var result = GraphicsAdapter.SelectPhysical([virtualDisplay, intel, nvidia], memory);
        Assert.Equal([nvidia, intel], result.Select(x => x.Adapter));
        Assert.Equal("8 GB", ComputerInfoText.FormatVideoMemory(result[0].Memory));
        Assert.Equal("", ComputerInfoText.FormatVideoMemory(result[1].Memory));
        // 虚拟机里只有虚拟适配器时仍要列出；ARM 处理器自带的显卡不是 PCI 设备，查不到显存
        Assert.Single(GraphicsAdapter.SelectPhysical([virtualDisplay], memory));
        Assert.Equal(0UL, GraphicsAdapter.SelectPhysical([new("Qualcomm(R) Adreno(TM) X1-85 GPU", "31.0.0.0", @"ACPI\QCOM0C36\0")], memory)[0].Memory);
    }


    [Fact]
    public void Memory_TwoModules_SkipsEmptySlotAndFirmwareChip()
    {
        byte[] table = BuildTable(
            // 前面放一个别的结构，确认能跳过它的字符串区
            BuildStructure(0, 0x18, "American Megatrends", "1008"),
            BuildModule(16384, 0x1A, 3600, 3200, "DIMM1", "A-DATA"),
            BuildModule(0, 0x02, 0, 0, "DIMM2"),
            BuildModule(16384, 0x1A, 3600, 3200, "DIMM3", "A-DATA"),
            BuildModule(16, 0x09, 0, 0));
        List<MemoryModule> modules = SmbiosMemoryTable.Parse(table);
        Assert.Equal([new MemoryModule(16384, "DDR4", 3200), new MemoryModule(16384, "DDR4", 3200)], modules);
        Assert.Equal("2 × 16 GB · 3200 MT/s", SmbiosMemoryTable.Describe(modules));
    }


    [Fact]
    public void Memory_ExtendedSizeAndMixedModules()
    {
        byte[] large = BuildModule(0x7FFF, 0x22, 5600, 0, "DIMM1");
        BinaryPrimitives.WriteUInt32LittleEndian(large.AsSpan(0x1C), 49152);
        List<MemoryModule> modules = SmbiosMemoryTable.Parse(BuildTable(large, BuildModule(8192, 0x22, 4800, 4800, "DIMM2")));
        Assert.Equal(49152, modules[0].SizeMB);
        // 没有当前速率时用标称速率
        Assert.Equal(5600, modules[0].Speed);
        Assert.Equal("1 × 48 GB + 1 × 8 GB · 4800 MT/s", SmbiosMemoryTable.Describe(modules));
    }


    [Fact]
    public void Memory_CountSlots()
    {
        const byte Dimm = 0x09, RowOfChips = 0x0B, Sodimm = 0x0D;
        byte[] empty = BuildSlot(0, 0x02, Dimm);
        byte[] ddr4 = BuildSlot(16384, 0x1A, Dimm);
        // BIOS 芯片不算插槽
        Assert.Equal((2, 4), SmbiosMemoryTable.CountSlots(BuildTable(empty, ddr4, empty, ddr4, BuildSlot(16, 0x09, 0x05))));
        Assert.Equal((1, 2), SmbiosMemoryTable.CountSlots(BuildTable(BuildSlot(8192, 0x22, Sodimm), BuildSlot(0, 0x02, 0x02))));
        // 焊在主板上的内存没有插槽，包括填成 SODIMM 的 LPDDR，以及焊接一条、另有一个插槽的
        Assert.Null(SmbiosMemoryTable.CountSlots(BuildTable(BuildSlot(8192, 0x22, RowOfChips), BuildSlot(8192, 0x22, RowOfChips))));
        Assert.Null(SmbiosMemoryTable.CountSlots(BuildTable(BuildSlot(8192, 0x23, Sodimm))));
        Assert.Null(SmbiosMemoryTable.CountSlots(BuildTable(BuildSlot(8192, 0x1A, RowOfChips), BuildSlot(0, 0x02, Sodimm))));
        Assert.Null(SmbiosMemoryTable.CountSlots(BuildTable(empty)));
        Assert.Null(SmbiosMemoryTable.CountSlots([]));
        byte[] table = BuildTable(ddr4, empty);
        for (int length = 0; length < table.Length; length++)
        {
            Assert.InRange(SmbiosMemoryTable.CountSlots(table.AsSpan(0, length))?.Total ?? 1, 1, 2);
        }

        static byte[] BuildSlot(ushort size, byte memoryType, byte formFactor)
        {
            byte[] data = BuildModule(size, memoryType, 0, 0, "DIMM");
            data[0x0E] = formFactor;
            return data;
        }
    }


    [Fact]
    public void Memory_BrokenTable_ReturnsParsedPart()
    {
        byte[] table = BuildTable(BuildModule(8192, 0x18, 1600, 1600, "DIMM1"), BuildModule(8192, 0x18, 1600, 1600, "DIMM2"));
        Assert.Empty(SmbiosMemoryTable.Parse([]));
        // 在任意位置截断都不能越界或死循环
        for (int length = 0; length < table.Length; length++)
        {
            Assert.InRange(SmbiosMemoryTable.Parse(table.AsSpan(0, length)).Count, 0, 2);
        }
        Assert.Empty(SmbiosMemoryTable.Parse(new byte[64]));
        Assert.Equal("", SmbiosMemoryTable.Describe([]));
    }


    [Fact]
    public void FormatPlainText()
    {
        string text = ComputerInfoText.FormatPlainText(
            ("处理器", [new ComputerInfoItem { Name = "Intel Core i5-12600KF", Detail = "10 核 16 线程 · 3.7 GHz" }]),
            // 组装机没有设备型号、还没读取完的类别为 null，都不占行
            ("设备型号", []),
            ("主板", null),
            ("显示器", [new ComputerInfoItem { Name = "A", Detail = "2560 × 1440 · 180 Hz" }, new ComputerInfoItem { Name = "B" }]));
        Assert.Equal(["处理器: Intel Core i5-12600KF · 10 核 16 线程 · 3.7 GHz", "显示器: A · 2560 × 1440 · 180 Hz", "显示器: B"], text.Split(Environment.NewLine));
        Assert.Equal("", ComputerInfoText.FormatPlainText(("主板", null)));
    }


    /// <summary>拼出 <c>GetSystemFirmwareTable('RSMB')</c> 的返回格式：8 字节头部加各结构，以 Type 127 结尾。</summary>
    private static byte[] BuildTable(params byte[][] structures)
    {
        return [.. new byte[8], .. structures.SelectMany(x => x), .. BuildStructure(127, 4)];
    }


    private static byte[] BuildStructure(byte type, byte length, params string[] strings)
    {
        byte[] data = new byte[length];
        data[0] = type;
        data[1] = length;
        byte[] text = strings.Length == 0 ? [0, 0] : [.. strings.SelectMany(x => System.Text.Encoding.ASCII.GetBytes(x + "\0")), 0];
        return [.. data, .. text];
    }


    private static byte[] BuildModule(ushort size, byte memoryType, ushort speed, ushort configuredSpeed, params string[] strings)
    {
        byte[] data = BuildStructure(17, 0x28, strings);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x0C), size);
        data[0x12] = memoryType;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x15), speed);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x20), configuredSpeed);
        return data;
    }

}
