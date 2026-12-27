using Serilog;
using System;
using System.Diagnostics.CodeAnalysis;
using Vanara.PInvoke;

namespace Starward.RPC;

/// <summary>
/// 立即结束当前进程。
/// </summary>
public static class ProcessExitHelper
{

    /// <summary>
    /// 结束进程前的收尾工作，如关闭数据库连接。直接终止进程不会触发 <see cref="AppDomain.ProcessExit"/>，
    /// 依赖它的收尾要改在这里注册。在调用 <see cref="ExitImmediately"/> 的线程上执行，应尽快返回。
    /// </summary>
    public static event Action? Exiting;


    /// <summary>
    /// 执行收尾并写完日志后立即结束当前进程，不返回。WinUI 启动之后要直接退出时用它，不要用 <see cref="Environment.Exit(int)"/>：
    /// 后者会依次卸载各个 DLL，Windows App SDK 卸载时又去调用系统的 CoreMessaging.dll，
    /// 在 Windows 10 22H2 上必定以 0xC0000602 崩溃，并弹出「快速异常检测失败」。
    /// 直接终止进程不会执行 DLL 的卸载代码；文件、互斥锁等由系统回收，需要保存的数据须在调用前或 <see cref="Exiting"/> 中写完。
    /// </summary>
    /// <param name="exitCode">进程退出码。</param>
    [DoesNotReturn]
    public static void ExitImmediately(int exitCode)
    {
        try
        {
            Exiting?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Clean up before exit");
        }
        try
        {
            Log.CloseAndFlush();
        }
        catch { }
        Kernel32.TerminateProcess(Kernel32.GetCurrentProcess(), unchecked((uint)exitCode));
        // 正常走不到这里，只在终止失败时兜底
        Environment.Exit(exitCode);
    }

}
