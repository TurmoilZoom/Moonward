namespace Starward.Features.GamepadControl;


/// <summary>手柄按键可以触发的动作。数值保存在设置里，不能改动。</summary>
internal enum GamepadButtonAction
{
    None = 0,
    Screenshot = 1,
    KeyboardKeys = 2,
    ScreenRecord = 3,
    InstantReplay = 4,
    PerformanceOverlay = 5,
}


/// <summary>
/// 手柄上一种操作（如双击导航键）对应的动作，直接读写设置。
/// </summary>
/// <param name="actionSetting">保存动作的设置名。</param>
/// <param name="keysSetting">保存键盘按键文本的设置名。</param>
internal sealed class GamepadButtonMapping(string actionSetting, string keysSetting)
{

    /// <summary>按下导航键。</summary>
    public static readonly GamepadButtonMapping GuidePress = new(nameof(AppConfig.GamepadGuideButtonMode), nameof(AppConfig.GamepadGuideButtonMapKeys));

    /// <summary>双击导航键。</summary>
    public static readonly GamepadButtonMapping GuideDoublePress = new(nameof(AppConfig.GamepadGuideDoublePressMode), nameof(AppConfig.GamepadGuideDoublePressMapKeys));

    /// <summary>长按导航键。开启模拟输入时长按固定用来打开主窗口，这里的设置不生效。</summary>
    public static readonly GamepadButtonMapping GuideLongPress = new(nameof(AppConfig.GamepadGuideLongPressMode), nameof(AppConfig.GamepadGuideLongPressMapKeys));

    /// <summary>按下分享键。</summary>
    public static readonly GamepadButtonMapping SharePress = new(nameof(AppConfig.GamepadShareButtonMode), nameof(AppConfig.GamepadShareButtonMapKeys));


    /// <summary>动作。</summary>
    public GamepadButtonAction Action
    {
        get => (GamepadButtonAction)AppConfig.GetValue(0, actionSetting);
        set => AppConfig.SetValue((int)value, actionSetting);
    }


    /// <summary>动作为 <see cref="GamepadButtonAction.KeyboardKeys"/> 时要按下的键盘按键，用空格分隔。</summary>
    public string? KeysText
    {
        get => AppConfig.GetValue<string>(null, keysSetting);
        set => AppConfig.SetValue(value, keysSetting);
    }

}
