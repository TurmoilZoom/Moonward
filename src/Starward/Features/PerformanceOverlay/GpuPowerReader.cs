using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 用显卡驱动自带的库读取功耗的瓦数和降频原因：系统接口只给功耗占上限的百分比，不给降频原因。
/// 库都随驱动安装，本软件不附带；没有时由调用方退回百分比。
/// </summary>
/// <remarks>不是线程安全的，由 <see cref="PerformanceSampler"/> 加锁调用。</remarks>
internal interface IGpuPowerReader : IDisposable
{

    /// <summary>在驱动里找到这块显卡。</summary>
    /// <param name="location">显卡的位置。</param>
    /// <returns>找不到或确定读不到时为 null；本对象释放后不能再用。</returns>
    IGpuPowerSource? Find(in GpuLocation location);


    /// <summary>加载系统目录里的驱动库。</summary>
    /// <param name="fileName">文件名。</param>
    /// <param name="library">库的句柄，用完要释放。</param>
    /// <returns>没有安装对应的驱动时为 false。</returns>
    static bool TryLoadLibrary(string fileName, out nint library)
    {
        // 用完整路径加载：只写文件名会先找程序目录和当前目录，可能载入来历不明的同名文件
        return NativeLibrary.TryLoad(Path.Combine(Environment.SystemDirectory, fileName), out library);
    }

}


/// <summary>一块能读功耗或降频原因的显卡。</summary>
internal interface IGpuPowerSource
{

    /// <summary>读取一次。</summary>
    /// <returns>驱动报错，或这块显卡什么都读不到时为 null。</returns>
    GpuPowerReading? Read();

}


/// <summary>用来在驱动的库里找到同一块显卡。各家的序号与系统里的显卡顺序不一定相同，不能按序号找。</summary>
/// <param name="Luid">显卡的 LUID。</param>
/// <param name="Bus">PCI 总线号。</param>
/// <param name="Device">PCI 设备号。</param>
/// <param name="Function">PCI 功能号。</param>
internal readonly record struct GpuLocation(long Luid, uint Bus, uint Device, uint Function);


/// <summary>一次读数。</summary>
/// <param name="Watts">功耗（瓦），不支持或暂时没有数值时为 null。</param>
/// <param name="LimitWatts">功耗上限（瓦），驱动不提供时为 null。</param>
/// <param name="IsIntegrated">是不是核显，它的功耗已经算在处理器里。</param>
/// <param name="Throttle">这一瞬间的降频原因，驱动不提供时为 null。</param>
internal readonly record struct GpuPowerReading(double? Watts, double? LimitWatts = null, bool IsIntegrated = false, GpuThrottle? Throttle = null);
