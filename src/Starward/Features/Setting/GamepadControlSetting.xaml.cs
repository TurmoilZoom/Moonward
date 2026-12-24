using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Starward.Features.GamepadControl;
using Starward.Frameworks;
using System.Collections.Generic;


namespace Starward.Features.Setting;

public sealed partial class GamepadControlSetting : PageBase
{

    private readonly ILogger<GamepadControlSetting> _logger = AppConfig.GetLogger<GamepadControlSetting>();




    public GamepadControlSetting()
    {
        ButtonMappings =
        [
            new(GamepadButtonMapping.GuidePress, "\uE9A1", Lang.GamepadControlSetting_GuideButton),
            new(GamepadButtonMapping.GuideDoublePress, "\uE9A1", Lang.GamepadControlSetting_GuideButtonDoublePress, Lang.GamepadControlSetting_DoublePressDesc),
            _guideLongPress,
            new(GamepadButtonMapping.SharePress, "\uE7D4", Lang.GamepadControlSetting_ShareButton),
        ];
        UpdateButtonMappings();
        InitializeComponent();
        DetectedGameInputRedist();
    }



    public bool EnableGamepadController
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                AppConfig.EnableGamepadController = value;
                if (value)
                {
                    GamepadController.Initialize();
                }
                else
                {
                    GamepadController.Disable();
                }
                UpdateButtonMappings();
                DetectedGameInputRedist();
            }
        }
    } = AppConfig.EnableGamepadController;


    /// <summary>
    /// 模拟输入
    /// </summary>
    public bool EnableGamepadSimulateInput
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                GamepadController.EnableGamepadSimulateInput = value;
                AppConfig.EnableGamepadSimulateInput = value;
                UpdateButtonMappings();
            }
        }
    } = AppConfig.EnableGamepadSimulateInput;




    /// <summary>
    /// 按 GameInput 组件的状态显示对应的提示，三种提示最多出现一种。
    /// 没启用手柄增强时不会去初始化组件，此时「未初始化」不算失败。
    /// </summary>
    private void DetectedGameInputRedist()
    {
        try
        {
            bool outdate = GamepadController.GameInputRedistOutdate;
            bool needInstall = !outdate && GamepadController.NeedInstallGameInputRedist;
            bool failed = !outdate && !needInstall && EnableGamepadController && !GamepadController.Initialized;
            TextBlock_GameInputRedistOutdate.Visibility = outdate ? Visibility.Visible : Visibility.Collapsed;
            TextBlock_NeedInstallGameInputRedistOnWin10.Visibility = needInstall ? Visibility.Visible : Visibility.Collapsed;
            TextBlock_GameInputInitializeFailed.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
        }
        catch { }
    }



    #region Button Mapping


    private readonly GamepadButtonMappingItem _guideLongPress = new(GamepadButtonMapping.GuideLongPress, "\uE9A1", Lang.GamepadControlSetting_GuideButtonLongPress);


    /// <summary>各按键的映射。</summary>
    public List<GamepadButtonMappingItem> ButtonMappings { get; }


    /// <summary>按键映射的补充说明。</summary>
    public string PerformanceOverlayDescription => string.Format(Lang.PerformanceOverlay_GamepadDescription, Lang.PerformanceOverlay_PerformanceMonitor);


    public string RecordingDescription => string.Format(Lang.GamepadControlSetting_ButtonMappingRecordingDesc, Lang.ScreenRecord_GameRecording);


    /// <summary>手柄增强或模拟输入的开关变化后，更新各行能否修改。</summary>
    private void UpdateButtonMappings()
    {
        foreach (GamepadButtonMappingItem item in ButtonMappings)
        {
            item.IsEnabled = EnableGamepadController;
        }
        if (EnableGamepadSimulateInput)
        {
            _guideLongPress.IsEnabled = false;
            _guideLongPress.Description = Lang.GamepadControlSetting_LongPressReservedDesc;
        }
        else
        {
            _guideLongPress.Description = Lang.GamepadControlSetting_LongPressDesc;
        }
    }


    #endregion



}
