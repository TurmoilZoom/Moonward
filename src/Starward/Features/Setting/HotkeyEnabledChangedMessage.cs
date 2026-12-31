namespace Starward.Features.Setting;

/// <summary>
/// 某个全局快捷键被启用或禁用。托盘菜单和设置页都能切换，设置页开着时靠它跟上托盘里的改动。
/// 由 <see cref="HotkeyManager.SetEnabled"/> 在 UI 线程发送。
/// </summary>
internal sealed class HotkeyEnabledChangedMessage
{

    /// <summary>热键 Id，见 <see cref="HotkeyManager.GetHotkeyInfo"/>。</summary>
    public int HotkeyId { get; }


    /// <param name="hotkeyId">热键 Id。</param>
    public HotkeyEnabledChangedMessage(int hotkeyId)
    {
        HotkeyId = hotkeyId;
    }

}
