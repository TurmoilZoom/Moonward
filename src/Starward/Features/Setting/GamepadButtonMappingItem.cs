using CommunityToolkit.Mvvm.ComponentModel;
using Starward.Features.GamepadControl;
using System;


namespace Starward.Features.Setting;


/// <summary>「手柄增强」页中一行按键映射。</summary>
public sealed partial class GamepadButtonMappingItem : ObservableObject
{

    /// <summary>选项的显示顺序，与保存的数值无关。</summary>
    private static readonly GamepadButtonAction[] Actions = [GamepadButtonAction.None, GamepadButtonAction.Screenshot, GamepadButtonAction.ScreenRecord, GamepadButtonAction.InstantReplay, GamepadButtonAction.PerformanceOverlay, GamepadButtonAction.KeyboardKeys];

    private readonly GamepadButtonMapping _mapping;


    /// <param name="mapping">对应的手柄操作。</param>
    /// <param name="glyph">按键图标，字体为 Xbox Fluent v2。</param>
    /// <param name="title">按键名称。</param>
    /// <param name="description">说明，没有时为 null。</param>
    internal GamepadButtonMappingItem(GamepadButtonMapping mapping, string glyph, string title, string? description = null)
    {
        _mapping = mapping;
        Glyph = glyph;
        Title = title;
        Description = description;
        ActionIndex = Math.Max(0, Array.IndexOf(Actions, mapping.Action));
        KeysText = mapping.KeysText ?? "";
        _isLoaded = true;
    }


    /// <summary>为 false 时正在读取已保存的设置，不用写回。</summary>
    private readonly bool _isLoaded;


    public string Glyph { get; }


    public string Title { get; }


    /// <summary>与 <see cref="Actions"/> 一一对应的选项文本。</summary>
    public string[] ActionOptions { get; } = [Lang.GamepadControlSetting_NoAction, Lang.GamepadControlSetting_GameScreenshot, Lang.ScreenRecord_GameRecording, Lang.InstantReplay_InstantReplay, Lang.PerformanceOverlay_PerformanceMonitor, Lang.GamepadControlSetting_KeyboardKeys];


    public string? Description
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasDescription));
            }
        }
    }

    public bool HasDescription => !string.IsNullOrEmpty(Description);


    /// <summary>能否修改。</summary>
    public bool IsEnabled { get; set => SetProperty(ref field, value); }


    public int ActionIndex
    {
        get; set
        {
            // 控件重建选项时会先写回 -1，不能存进设置
            if (value >= 0 && SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(IsKeyboardKeys));
                if (_isLoaded)
                {
                    _mapping.Action = Actions[value];
                    GamepadController.UpdateGuideButtonTakeover();
                    IsKeysSaved = false;
                }
            }
        }
    }


    public bool IsKeyboardKeys => Actions[ActionIndex] is GamepadButtonAction.KeyboardKeys;


    /// <summary>映射的键盘按键，用空格分隔。</summary>
    public string KeysText
    {
        get; set
        {
            if (SetProperty(ref field, value) && _isLoaded)
            {
                IsKeysSaved = GamepadController.TrySetMapKeys(_mapping, value, out string? errorKey);
                KeysError = IsKeysSaved ? null : $"{Lang.GamepadControlSetting_UnrecognizedKey}: {errorKey}";
            }
        }
    } = "";


    public bool IsKeysSaved { get; set => SetProperty(ref field, value); }


    /// <summary>按键文本无法识别时的提示。</summary>
    public string? KeysError
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasKeysError));
            }
        }
    }

    public bool HasKeysError => !string.IsNullOrEmpty(KeysError);


}
