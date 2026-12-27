using Microsoft.Extensions.Logging;
using Microsoft.Graphics.Display;
using System;
using Windows.Foundation;

namespace Starward.Helpers;

/// <summary>
/// 订阅与释放窗口所在显示器的色彩信息（<see cref="DisplayInformation"/>）。
/// </summary>
internal static class DisplayInformationExtension
{


    /// <summary>
    /// 订阅失败的原因在同一台电脑上不会变，只记一次日志，免得每打开一次图片就写一遍堆栈。
    /// </summary>
    private static bool _subscribeFailureLogged;


    /// <summary>
    /// 订阅显示器色彩信息变化（开关 HDR、换显示器等）。不会抛出异常。
    /// Windows 10 22H2 上订阅会返回 E_INVALIDARG，而读取当前色彩信息是正常的，所以失败时只是收不到变化通知。
    /// </summary>
    /// <param name="displayInformation">由 <see cref="DisplayInformation.CreateForWindowId"/> 创建的实例。</param>
    /// <param name="handler">色彩信息变化时的处理方法。</param>
    /// <returns>是否订阅成功。</returns>
    public static bool TrySubscribeAdvancedColorInfoChanged(this DisplayInformation displayInformation, TypedEventHandler<DisplayInformation, object> handler)
    {
        try
        {
            displayInformation.AdvancedColorInfoChanged += handler;
            return true;
        }
        catch (Exception ex)
        {
            if (!_subscribeFailureLogged)
            {
                _subscribeFailureLogged = true;
                AppConfig.GetLogger<DisplayInformation>().LogWarning(ex, "Subscribe to display color information changes");
            }
            return false;
        }
    }


    /// <summary>
    /// 取消订阅并释放。不会抛出异常，须在创建它的 UI 线程调用。
    /// 之前订阅失败的，取消订阅时仍会调用系统接口、可能再次报错，所以两步分开处理，保证一定会释放：
    /// 不释放而留给垃圾回收在后台线程销毁，之后可能随机崩溃（WindowsAppSDK issue 6298）。
    /// </summary>
    /// <param name="displayInformation">要释放的实例，为 <see langword="null"/> 时忽略。</param>
    /// <param name="handler">订阅时传入的处理方法。</param>
    public static void UnsubscribeAndDispose(this DisplayInformation? displayInformation, TypedEventHandler<DisplayInformation, object> handler)
    {
        if (displayInformation is null)
        {
            return;
        }
        try
        {
            displayInformation.AdvancedColorInfoChanged -= handler;
        }
        catch { }
        try
        {
            displayInformation.Dispose();
        }
        catch { }
    }


}
