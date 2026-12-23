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




    private void DetectedGameInputRedist()
    {
        try
        {
            if (GamepadController.GameInputRedistOutdate)
            {
                TextBlock_GameInputRedistOutdate.Visibility = Visibility.Visible;
            }
            else if (GamepadController.NeedInstallGameInputRedist)
            {
                TextBlock_NeedInstallGameInputRedistOnWin10.Visibility = Visibility.Visible;
            }
            else if (!GamepadController.Initialized)
            {
                TextBlock_GameInputInitializeFailed.Visibility = Visibility.Collapsed;
            }
        }
        catch { }
    }



    #region Button Mapping


    private readonly GamepadButtonMappingItem _guideLongPress = new(GamepadButtonMapping.GuideLongPress, "\uE9A1", Lang.GamepadControlSetting_GuideButtonLongPress);


    /// <summary>各按键的映射。</summary>
    public List<GamepadButtonMappingItem> ButtonMappings { get; }


    /// <summary>按键映射的补充说明。</summary>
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
